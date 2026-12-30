// 使用随 Windows SDK 安装的资源编译器，普通 PowerShell 无需先启动 VS 开发者终端。
fn main() {
    #[cfg(windows)]
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("windows") {
        compile_dialog();
    }
}

#[cfg(windows)]
fn compile_dialog() {
    use std::{env, fs, path::PathBuf, process::Command};

    // NuGet 集成构建显式提供同一版本的 SDK。直接 cargo run 时使用仓库中的相同绑定。
    println!("cargo:rerun-if-env-changed=ARTSREPORT_SDK_DIR");
    let project = PathBuf::from(env::var_os("CARGO_MANIFEST_DIR").unwrap());
    let sdk = env::var_os("ARTSREPORT_SDK_DIR")
        .map(PathBuf::from)
        .unwrap_or_else(|| project.join("../../../sdk"));
    let binding = sdk.join("rust/Runtime.rs");
    assert!(
        binding.is_file(),
        "未找到 Rust SDK 文件 {}",
        binding.display()
    );
    println!("cargo:rerun-if-changed={}", binding.display());
    println!(
        "cargo:rustc-env=ARTSREPORT_RUNTIME_RS={}",
        binding.display()
    );
    println!("cargo:rerun-if-changed=app.manifest");
    println!("cargo:rerun-if-changed=report.rc");
    println!("cargo:rerun-if-env-changed=WindowsSdkDir");
    let root = env::var_os("WindowsSdkDir")
        .map(PathBuf::from)
        .unwrap_or_else(|| {
            PathBuf::from(env::var_os("ProgramFiles(x86)").expect("缺少 Windows SDK"))
                .join("Windows Kits/10")
        });
    let version = fs::read_dir(root.join("bin"))
        .expect("请安装 Windows SDK 或设置 WindowsSdkDir。")
        .flatten()
        .filter(|entry| entry.path().join("x64/rc.exe").is_file())
        .map(|entry| entry.file_name())
        .max()
        .expect("找不到 Windows SDK 的 x64/rc.exe。");
    let include = root.join("Include").join(&version);
    let resource = PathBuf::from(env::var_os("OUT_DIR").unwrap()).join("report.res");
    let status = Command::new(root.join("bin").join(version).join("x64/rc.exe"))
        .args(["/nologo", "/I"])
        .arg(include.join("um"))
        .arg("/I")
        .arg(include.join("shared"))
        .arg("/fo")
        .arg(&resource)
        .arg("report.rc")
        .status()
        .expect("无法启动 Windows 资源编译器。");
    assert!(status.success(), "报表窗口资源编译失败。");
    println!("cargo:rustc-link-arg-bins={}", resource.display());
    println!("cargo:rustc-link-arg-bins=/MANIFEST:EMBED");
    println!(
        "cargo:rustc-link-arg-bins=/MANIFESTINPUT:{}",
        project.join("app.manifest").display()
    );
    println!("cargo:rustc-link-arg-bins=/MANIFESTDEPENDENCY:type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'");
}
