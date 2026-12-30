//! 导出和打印共用 sdk/c/include/artsreport_native.h 定义的四字符串接口。
use libloading::Library;
use std::ffi::{c_char, c_int, CStr, CString};
use std::mem::ManuallyDrop;
use std::path::{absolute, Path};

type Invoke =
    unsafe extern "C" fn(*const c_char, *const c_char, *const c_char, *const c_char) -> c_int;
type LastError = unsafe extern "C" fn(*mut c_char, c_int) -> c_int;

/// <summary>仅允许调用与 Invoke 签名一致的原生函数。</summary>
pub(super) enum Action {
    Html,
    Pdf,
    #[cfg(windows)]
    Print,
}

/// <summary>NativeAOT 运行时随进程退出，不能在每次操作后卸载。</summary>
pub(super) struct Engine(ManuallyDrop<Library>);

impl Engine {
    /// <summary>从已指定的完整发布目录加载原生库，不按文件名搜索系统路径。</summary>
    pub(super) fn load(path: &Path) -> Result<Self, String> {
        let path = absolute(path).map_err(|e| e.to_string())?;
        let library = unsafe { Library::new(&path) }
            .map_err(|e| format!("无法加载 {}：{e}", path.display()))?;
        Ok(Self(ManuallyDrop::new(library)))
    }

    /// <summary>第三个参数在导出时为目标文件，在打印时为队列名，为空指针时按报表和系统设置选机。</summary>
    pub(super) fn call(
        &self,
        action: Action,
        template: &str,
        data: &str,
        target: Option<&str>,
        options: &str,
    ) -> Result<(), String> {
        let name = match action {
            Action::Html => "fa_render_preview_html",
            Action::Pdf => "fa_export_pdf",
            #[cfg(windows)]
            Action::Print => "fa_print_report",
        };
        let text = |s: &str| CString::new(s).map_err(|_| "报表参数中含有零字节。");
        let (template, data, target, options) = (
            text(template)?,
            text(data)?,
            target.map(text).transpose()?,
            text(options)?,
        );
        // 三个入口的 C ABI 签名相同，所有 UTF-8 字符串保持到同步调用完成。
        unsafe {
            let invoke = self
                .0
                .get::<Invoke>(name.as_bytes())
                .map_err(|e| format!("找不到 {name}：{e}"))?;
            let last_error = self
                .0
                .get::<LastError>(b"fa_last_error\0")
                .map_err(|e| format!("找不到 fa_last_error：{e}"))?;
            let code = invoke(
                template.as_ptr(),
                data.as_ptr(),
                target.as_ref().map_or(std::ptr::null(), |s| s.as_ptr()),
                options.as_ptr(),
            );
            if code != 0 {
                return Err(format!("{}（错误码 {code}）", read_error(*last_error)));
            }
        }
        Ok(())
    }
}

// 失败后立即在当前线程读取错误。返回码 3 表示需要更大的 UTF-8 缓冲区。
fn read_error(last_error: LastError) -> String {
    let mut buffer = vec![0_u8; 1024];
    loop {
        match unsafe { last_error(buffer.as_mut_ptr().cast(), buffer.len() as c_int) } {
            0 => {
                return CStr::from_bytes_until_nul(&buffer)
                    .map(|s| s.to_string_lossy().into_owned())
                    .unwrap_or_else(|_| "错误信息缺少结束符".into())
            }
            3 if buffer.len() < 1024 * 1024 => buffer.resize(buffer.len() * 2, 0),
            code => return format!("读取 fa_last_error 失败（错误码 {code}）"),
        }
    }
}
