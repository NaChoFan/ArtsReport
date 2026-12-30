//! 桌面按钮共用的模板、样本和报表调用。每次操作重新读取用户选中的文件。
use crate::{
    host::{self, Mode},
    native::{Action, Engine},
    read_text, CAPTION, TEMPLATE,
};
use serde_json::{json, Value};
use std::{
    fs,
    io::{ErrorKind, Write},
    path::{Path, PathBuf},
    sync::OnceLock,
};

fn project() -> &'static Path {
    Path::new(env!("CARGO_MANIFEST_DIR"))
}

fn repository() -> &'static Path {
    project().ancestors().nth(3).unwrap()
}

/// <summary>独立部署优先使用可执行文件同目录的配套资源，仓库 cargo run 保留原有目录布局。</summary>
fn deployment() -> Option<PathBuf> {
    let path = std::env::current_exe().ok()?.parent()?.to_path_buf();
    (path.join("ArtsReport.Runtime.dll").exists() || path.join(TEMPLATE).is_file()).then_some(path)
}

fn sample() -> PathBuf {
    deployment()
        .unwrap_or_else(|| project().join("output"))
        .join(TEMPLATE)
}

pub(super) fn sample_items(path: &Path) -> Result<Option<String>, String> {
    if path != sample() {
        return Ok(None);
    }
    let source = deployment().unwrap_or_else(|| project().parent().unwrap().to_path_buf());
    read_text(&source.join("items.json")).map(Some)
}

/// <summary>首次运行创建可编辑副本。重新启动保留用户的修改，原模板由两个控制台示例共用。</summary>
pub(super) fn prepare_sample() -> Result<PathBuf, String> {
    let file = sample();
    if !file.is_file() {
        if deployment().is_some() {
            return Err(format!("发布目录缺少示例模板 {}", file.display()));
        }
        let source = project().parent().unwrap().join(TEMPLATE);
        let template = read_text(&source)?;
        fs::create_dir_all(file.parent().unwrap()).map_err(|e| format!("无法创建模板目录：{e}"))?;
        match fs::File::create_new(&file) {
            Ok(mut out) => out
                .write_all(template.as_bytes())
                .map_err(|e| format!("无法写入示例模板：{e}"))?,
            Err(e) if e.kind() == ErrorKind::AlreadyExists && file.is_file() => (),
            Err(e) => return Err(format!("无法创建示例模板：{e}")),
        }
    }
    Ok(file)
}

/// <summary>相对路径以部署目录为基准，仓库开发时使用 Rust 项目目录。</summary>
pub(super) fn resolve(input: &str) -> Result<PathBuf, String> {
    let path = deployment()
        .unwrap_or_else(|| project().to_path_buf())
        .join(input.trim());
    let ext = path
        .extension()
        .and_then(|s| s.to_str())
        .unwrap_or_default();
    if !["json", "xml", "frx"]
        .iter()
        .any(|suffix| suffix.eq_ignore_ascii_case(ext))
    {
        return Err("请指定 JSON、XML 或 FRX 报表文件。".into());
    }
    std::path::absolute(path).map_err(|e| format!("模板路径无效：{e}"))
}

/// <summary>设计器可以接收尚不存在的保存目标，预览和打印始终要求文件可读。</summary>
struct Report {
    path: PathBuf,
    template: String,
    items: Option<String>,
}

impl Report {
    fn load(path: PathBuf) -> Result<Self, String> {
        let template = read_text(&path)?;
        // 仅自带销售单使用演示数据，不给用户选择的其他报表注入字段和参数。
        let items = sample_items(&path)?;
        Ok(Self {
            path,
            template,
            items,
        })
    }

    fn options(&self) -> Value {
        let mut options =
            json!({"templateFileName": self.path.file_name().unwrap().to_string_lossy()});
        if self.items.is_some() {
            options["parameters"] = json!({"Caption": CAPTION});
        }
        options
    }

    fn window_request(&self, mode: Mode) -> Result<Value, String> {
        let mut request = self.options();
        request["version"] = json!(1);
        request["template"] = json!(self.template);
        if matches!(mode, Mode::Design) {
            request["savePath"] = json!(self.path);
        }
        if let Some(text) = &self.items {
            let rows: Vec<Value> =
                serde_json::from_str(text).map_err(|e| format!("商品数据无效：{e}"))?;
            request["data"] = json!({"Items": rows});
            if matches!(mode, Mode::Design) {
                request["useDataForDesigner"] = json!(true);
            }
        }
        Ok(request)
    }
}

fn prepare_window(path: PathBuf, mode: Mode) -> Result<Value, String> {
    if matches!(mode, Mode::Design)
        && !path
            .try_exists()
            .map_err(|e| format!("无法检查模板：{e}"))?
    {
        return Ok(json!({"version": 1, "savePath": path}));
    }
    Report::load(path)?.window_request(mode)
}

/// <summary>向正式桌面宿主发送模板和本次授权的样本，只有确认保存才返回新路径。</summary>
pub(super) fn open(path: PathBuf, mode: Mode) -> Result<Option<PathBuf>, String> {
    let request = prepare_window(path, mode)?;
    // 发行包可将完整的 DesktopHost 放到原生库旁。仓库内也支持直接使用 Release 构建输出。
    let deployed =
        repository().join("artifacts/native/win-x64/DesktopHost/ArtsReport.DesktopHost.exe");
    let exe = if deployed.is_file() {
        deployed
    } else {
        repository().join(
            "src/ArtsReport.DesktopHost/bin/Release/net8.0-windows/ArtsReport.DesktopHost.exe",
        )
    };
    if !exe.is_file() {
        return Err("缺少桌面宿主。请按 Rust 示例 README 准备 DesktopHost。".into());
    }
    host::open(&exe, mode, request)
}

/// <summary>普通打印显式传入所选设备与份数。只有静默打印可省略队列名。</summary>
pub(super) enum Print {
    Selected(String, u16),
    Silent,
}

impl Print {
    fn submit(
        &self,
        report: &Report,
        send: impl FnOnce(Option<&str>, Value) -> Result<(), String>,
    ) -> Result<String, String> {
        let (printer, copies) = match self {
            Self::Selected(name, copies) if !name.trim().is_empty() && *copies > 0 => {
                (Some(name.as_str()), *copies)
            }
            Self::Selected(..) => return Err("打印机或份数无效，未提交打印。".into()),
            Self::Silent => (None, 1),
        };
        let mut options = report.options();
        options["copies"] = json!(copies);
        if report.items.is_some() {
            options["dataSourceName"] = json!("Items");
        }
        send(printer, options)?;
        let target = printer.unwrap_or("报表指定或系统默认打印机");
        Ok(format!(
            "已向{target}提交 {copies} 份，请在打印队列中查看进度。"
        ))
    }

    /// <summary>仅在用户明确点击后加载原生库。Windows DLL 保持到进程退出。</summary>
    pub(super) fn run(self, path: PathBuf) -> Result<String, String> {
        let report = Report::load(path)?;
        self.submit(&report, |printer, options| {
            if let Some(runtime) = crate::runtime::Runtime::current()? {
                let copies = match self {
                    Self::Selected(_, n) => n,
                    Self::Silent => 1,
                };
                return runtime.print(&report.path, report.items.as_deref(), printer, copies);
            }
            static ENGINE: OnceLock<Engine> = OnceLock::new();
            if ENGINE.get().is_none() {
                let dll = deployment()
                    .unwrap_or_else(|| repository().join("artifacts/native/win-x64"))
                    .join("ArtsReportPrint.dll");
                if !dll.is_file() {
                    return Err(
                        "缺少 ArtsReportPrint.dll，请按 Rust 示例 README 准备原生库。".into(),
                    );
                }
                let _ = ENGINE.set(Engine::load(&dll)?);
            }
            ENGINE.get().unwrap().call(
                Action::Print,
                &report.template,
                report.items.as_deref().unwrap_or_default(),
                printer,
                &options.to_string(),
            )
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sales() -> Report {
        Report {
            path: sample(),
            template: include_str!("../../hello.artsreport.json").into(),
            items: Some(include_str!("../../items.json").into()),
        }
    }

    #[test]
    fn only_design_can_save_and_authorize_sample_rows() {
        let sale = sales();
        let preview = sale.window_request(Mode::Preview).unwrap();
        assert_eq!(preview["data"]["Items"].as_array().unwrap().len(), 2);
        assert_eq!(preview["parameters"]["Caption"], CAPTION);
        for key in ["savePath", "useDataForDesigner", "dataSourceName"] {
            assert!(preview.get(key).is_none());
        }
        let design = sale.window_request(Mode::Design).unwrap();
        assert_eq!(design["savePath"], json!(sample()));
        assert_eq!(design["useDataForDesigner"], true);
    }

    #[test]
    fn blank_design_does_not_create_a_file_or_supply_rows() {
        let path = resolve(&format!(
            "output/新建测试单据-{}.artsreport.json",
            std::process::id()
        ))
        .unwrap();
        assert_eq!(
            prepare_window(path.clone(), Mode::Design).unwrap(),
            json!({"version":1,"savePath":path})
        );
        assert!(prepare_window(path.clone(), Mode::Preview).is_err());
        assert!(!path.exists());
    }

    #[test]
    fn custom_template_does_not_receive_sample_parameters() {
        let report = Report::load(project().parent().unwrap().join(TEMPLATE)).unwrap();
        let design = report.window_request(Mode::Design).unwrap();
        for key in ["data", "parameters", "useDataForDesigner"] {
            assert!(design.get(key).is_none());
        }
    }

    #[test]
    fn printing_routes_only_to_the_requested_queue() {
        let sale = sales();
        Print::Selected("测试队列".into(), 2)
            .submit(&sale, |printer, options| {
                assert_eq!(printer, Some("测试队列"));
                assert_eq!(options["copies"], 2);
                assert_eq!(options["dataSourceName"], "Items");
                Ok(())
            })
            .unwrap();
        Print::Silent
            .submit(&sale, |printer, options| {
                assert_eq!(printer, None);
                assert_eq!(options["copies"], 1);
                Ok(())
            })
            .unwrap();
        assert!(Print::Selected("".into(), 1)
            .submit(&sale, |_, _| panic!("不应调用打印接口"))
            .is_err());
    }
}
