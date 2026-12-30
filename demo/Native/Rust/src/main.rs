#[cfg(windows)]
mod dialogs;
#[cfg(windows)]
mod host;
mod native;
#[cfg(windows)]
mod report;
#[cfg(windows)]
mod runtime {
    include!(env!("ARTSREPORT_RUNTIME_RS"));
}
#[cfg(windows)]
mod window;

use std::path::{absolute, Path, PathBuf};
use std::process::ExitCode;
use std::{env, fs};

const TEMPLATE: &str = "hello.artsreport.json";
const CAPTION: &str = "销售清单 · Rust";

fn main() -> ExitCode {
    let args: Vec<_> = env::args_os().skip(1).map(PathBuf::from).collect();
    let result = match args.as_slice() {
        #[cfg(windows)]
        [] => window::run(false),
        #[cfg(windows)]
        [flag] if flag == Path::new("--verify-runtime") => window::run(true),
        [library, input, output] => export(library, input, output),
        _ => Err("Windows 桌面示例请直接运行 cargo run。导出用法：artsreport-rust <原生动态库路径> <输入目录> <输出目录>".into()),
    };
    match result {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("Rust 报表示例失败：{error}");
            ExitCode::FAILURE
        }
    }
}

/// 保留原有控制台入口，指定输出目录时不打开窗口，也不覆盖已有报表。
fn export(library: &Path, input: &Path, output: &Path) -> Result<(), String> {
    let template = read_text(&input.join(TEMPLATE))?;
    let items = read_text(&input.join("items.json"))?;
    let options = format!(
        r#"{{
        "templateFileName": "{TEMPLATE}",
        "dataSourceName": "Items",
        "parameters": {{ "Caption": "{CAPTION}" }}
    }}"#
    );
    let output = absolute(output).map_err(|e| e.to_string())?;
    let html = output.join("sales-rust.html");
    let pdf = output.join("sales-rust.pdf");
    for path in [&html, &pdf] {
        if path.try_exists().map_err(|e| e.to_string())? || path.is_symlink() {
            return Err(format!("文件已存在，请更换输出目录：{}", path.display()));
        }
    }
    let engine = native::Engine::load(library)?;
    fs::create_dir_all(&output).map_err(|e| format!("无法创建输出目录：{e}"))?;
    for (operation, path) in [(native::Action::Html, html), (native::Action::Pdf, pdf)] {
        let target = path.to_str().ok_or("输出路径必须能转换为 UTF-8")?;
        engine
            .call(operation, &template, &items, Some(target), &options)
            .map_err(|e| format!("{}：{e}", path.display()))?;
        println!("已生成 {}", path.display());
    }
    Ok(())
}

/// 模板和数据按 UTF-8 读取，同时兼容带 BOM 的 JSON、XML 和 FRX 文件。
fn read_text(path: &Path) -> Result<String, String> {
    let mut text =
        fs::read_to_string(path).map_err(|e| format!("无法读取 {}：{e}", path.display()))?;
    if text.starts_with('\u{feff}') {
        text.remove(0);
    }
    if text.trim().is_empty() {
        return Err(format!("文件内容为空：{}", path.display()));
    }
    Ok(text)
}
