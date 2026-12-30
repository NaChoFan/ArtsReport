//! 通过 DesktopHost 的标准输入输出打开产品窗口。每条消息为一行 UTF-8 JSON。
use serde_json::Value;
use std::io::{BufRead, BufReader, Read, Write};
use std::path::{Path, PathBuf};
use std::process::{Child, Command, Stdio};
use std::sync::mpsc::{self, RecvTimeoutError};
use std::time::{Duration, Instant};

const MAX_FRAME: usize = 16 * 1024 * 1024;

/// <summary>本次会话只打开一个设计或预览窗口。</summary>
#[derive(Clone, Copy)]
pub(super) enum Mode {
    Design,
    Preview,
}

/// <summary>在后台线程调用。只返回设计器已确认写入的路径，包括另存为的新路径。</summary>
pub(super) fn open(exe: &Path, mode: Mode, request: Value) -> Result<Option<PathBuf>, String> {
    let mut frame = serde_json::to_vec(&request).map_err(|e| format!("窗口请求编码失败：{e}"))?;
    if frame.len() > MAX_FRAME {
        return Err("窗口请求超过 16 MiB，请减小模板或样本数据。".into());
    }
    frame.push(b'\n');
    let argument = match mode {
        Mode::Design => "--design-stdin",
        Mode::Preview => "--show-stdin",
    };
    let mut child = Command::new(exe)
        .arg(argument)
        .current_dir(exe.parent().ok_or("未指定窗口宿主目录。")?)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .spawn()
        .map_err(|e| format!("无法启动 {}：{e}", exe.display()))?;

    let result = interact(&mut child, frame, mode);
    if result.is_err() {
        // 超时或协议错误时仅清理本次启动的宿主，不触碰其他报表窗口。
        let _ = child.kill();
        let _ = child.wait();
    }
    result
}

// 管道读写也计入启动超时。收到 ready 后，用户可任意时长编辑报表。
fn interact(child: &mut Child, frame: Vec<u8>, mode: Mode) -> Result<Option<PathBuf>, String> {
    let mut input = child.stdin.take().ok_or("无法写入窗口请求。")?;
    let mut output = BufReader::new(child.stdout.take().ok_or("无法读取窗口回执。")?);
    let (tx, rx) = mpsc::channel();
    std::thread::Builder::new()
        .spawn(move || {
            let result = (|| {
                input
                    .write_all(&frame)
                    .map_err(|e| format!("发送窗口请求失败：{e}"))?;
                let first = read_frame(&mut output)?;
                if first["state"] == "ready" {
                    tx.send(Ok(None)).map_err(|_| "窗口会话已结束。")?;
                    return read_frame(&mut output);
                }
                Ok(first)
            })();
            let _ = tx.send(result.map(Some));
        })
        .map_err(|e| format!("无法启动窗口通信：{e}"))?;

    let mut deadline = Some(Instant::now() + Duration::from_secs(120));
    let mut reply = None;
    loop {
        let status = child
            .try_wait()
            .map_err(|e| format!("无法读取窗口退出状态：{e}"))?;
        if let (Some(status), Some(value)) = (status, &reply) {
            return outcome(mode, value, status.code());
        }
        if deadline.is_some_and(|end| Instant::now() >= end) {
            return Err("窗口宿主响应超时，请检查 DesktopHost 和 WebView2。".into());
        }
        if reply.is_some() {
            std::thread::sleep(Duration::from_millis(50));
            continue;
        }
        // 宿主退出时仍可能有一条回执留在管道内，给读取线程留出处理时间。
        let timeout = if status.is_some() {
            Duration::from_secs(3)
        } else {
            Duration::from_millis(200)
        };
        match rx.recv_timeout(timeout) {
            Ok(result) => {
                reply = result?;
                deadline = reply
                    .as_ref()
                    .map(|_| Instant::now() + Duration::from_secs(10));
            }
            Err(RecvTimeoutError::Timeout) if status.is_none() => continue,
            Err(_) => return Err("窗口宿主退出，未收到结束回执。".into()),
        }
    }
}

fn read_frame(reader: &mut impl BufRead) -> Result<Value, String> {
    let mut bytes = Vec::new();
    reader
        .take((MAX_FRAME + 1) as u64)
        .read_until(b'\n', &mut bytes)
        .map_err(|e| format!("读取窗口回执失败：{e}"))?;
    if bytes.pop() != Some(b'\n') {
        return Err("窗口回执不完整或超过 16 MiB。".into());
    }
    let value: Value = serde_json::from_slice(&bytes).map_err(|e| format!("窗口回执无效：{e}"))?;
    if value["version"] != 1 {
        return Err("窗口协议版本不匹配。".into());
    }
    Ok(value)
}

fn outcome(mode: Mode, value: &Value, code: Option<i32>) -> Result<Option<PathBuf>, String> {
    let path = match (mode, value["saved"].as_bool()) {
        (_, Some(false)) => None,
        (Mode::Design, Some(true)) => Some(
            value["filePath"]
                .as_str()
                .map(PathBuf::from)
                .filter(|path| path.is_absolute())
                .ok_or("设计已保存，但回执缺少完整路径。")?,
        ),
        _ => return Err("窗口回执缺少有效的保存状态。".into()),
    };
    match (value["state"].as_str(), code) {
        (Some("completed"), Some(0)) | (Some("canceled"), Some(3)) => Ok(path),
        (Some("failed"), Some(1)) => {
            let error = value["error"].as_str().unwrap_or("窗口调用失败。");
            match path {
                Some(file) => Err(format!("文件已保存到 {}。{error}", file.display())),
                None => Err(error.into()),
            }
        }
        _ => Err("窗口结束回执与进程退出状态不一致。".into()),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn only_confirmed_saves_change_the_selected_path() {
        let file = std::env::temp_dir().join("销售 清单.json");
        let mut reply = json!({"state":"completed", "saved":false, "filePath":file});
        assert_eq!(outcome(Mode::Design, &reply, Some(0)), Ok(None));
        reply["saved"] = true.into();
        assert_eq!(outcome(Mode::Design, &reply, Some(0)), Ok(Some(file)));
        assert!(outcome(Mode::Preview, &reply, Some(0)).is_err());
        assert!(outcome(Mode::Design, &reply, Some(1)).is_err());
    }

    #[test]
    fn failure_after_save_preserves_error_and_path() {
        let file = std::env::temp_dir().join("报表.json");
        let reply = json!({"state":"failed", "saved":true, "filePath":file, "error":"回传失败"});
        let error = outcome(Mode::Design, &reply, Some(1)).unwrap_err();
        assert!(error.contains("报表.json") && error.contains("回传失败"));
    }

    #[test]
    fn reject_truncated_and_incompatible_frames() {
        assert!(read_frame(&mut &b"{\"version\":1}"[..]).is_err());
        assert!(read_frame(&mut &b"{\"version\":2}\n"[..]).is_err());
    }
}
