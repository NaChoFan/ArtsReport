# 构建两个原生界面。运行时和图形依赖由双运行时发行脚本选择，不写入或混用其它版本。
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$SdkDirectory = "$PSScriptRoot/../sdk"
)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw '此脚本需要 Windows x64、MSVC 和 Rust MSVC 工具链。' }
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").ProviderPath
$sdk = (Resolve-Path -LiteralPath $SdkDirectory).ProviderPath
$out = [IO.Path]::GetFullPath($OutputDirectory, $PWD.Path)
foreach ($file in @('cpp/Report.hpp','cpp/Runtime.hpp','cpp/ProductWindow.cpp','cpp/Report.cpp','c/include/artsreport_runtime.h','rust/Runtime.rs')) {
    if (!(Test-Path -LiteralPath (Join-Path $sdk $file) -PathType Leaf)) { throw "SDK 缺少 $file" }
}

# 将中间文件留在仓库忽略的构建目录。每次从已选择的 SDK 目录编译 C++ 和 Rust 绑定。
$cppOut = Join-Path $root ".artifacts/runtime-demos/cpp-$([guid]::NewGuid().ToString('N'))"
$cargoOut = Join-Path $root '.artifacts/runtime-demos/cargo'
& "$root/demo/Cpp/build.ps1" -CompileOnly -OutputDirectory $cppOut -SdkDirectory $sdk
$previousSdk = $env:ARTSREPORT_SDK_DIR
Push-Location -LiteralPath "$root/demo/Native/Rust"
try {
    $env:ARTSREPORT_SDK_DIR = $sdk
    & cargo build --locked --release --target x86_64-pc-windows-msvc --target-dir $cargoOut
    if ($LASTEXITCODE -ne 0) { throw 'Rust 桌面示例编译失败。' }
} finally {
    $env:ARTSREPORT_SDK_DIR = $previousSdk
    Pop-Location
}

New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath "$cppOut/Demo.Cpp.exe" -Destination $out -Force
Copy-Item -LiteralPath "$cargoOut/x86_64-pc-windows-msvc/release/artsreport-rust.exe" -Destination $out -Force
foreach ($file in @('hello.artsreport.json', 'items.json')) {
    $target = Join-Path $out $file
    if (!(Test-Path -LiteralPath $target)) { Copy-Item -LiteralPath "$root/demo/Native/$file" -Destination $target }
}
Write-Output "C++ 和 Rust 桌面示例构建完成 $out"
