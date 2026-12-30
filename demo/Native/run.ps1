param(
    [Parameter(Mandatory)][string]$NativeDirectory,
    [ValidateSet('Both', 'Cpp', 'Rust')][string]$Language = 'Both',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$OutputDirectory = "output/sales-$(Get-Date -Format 'yyyyMMdd-HHmmss-fff')"
)
$ErrorActionPreference = 'Stop'

# 仅从调用方指定的发布目录加载原生库，避免误用 PATH 上的其他版本。
$windows = $env:OS -eq 'Windows_NT'
if (!$windows -and $Language -ne 'Rust') { throw 'C++ SDK 需要 Windows x64。其他平台请指定 -Language Rust。' }
$name = if ($windows) { 'ArtsReportPrint.dll' } elseif ($IsMacOS) { 'libArtsReportPrint.dylib' } else { 'libArtsReportPrint.so' }
$library = (Resolve-Path -LiteralPath (Join-Path $NativeDirectory $name)).ProviderPath
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)

if ($Language -ne 'Rust') {
    # 普通 PowerShell 和 VS 开发者终端都可直接运行。
    if ($env:VSCMD_ARG_TGT_ARCH -ne 'x64') {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
        $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if (!$vs) { throw '请安装 Visual Studio x64 C++ 工具和 Windows SDK。' }
        & "$vs/Common7/Tools/Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
    }

    $sdk = (Resolve-Path -LiteralPath "$PSScriptRoot/../../sdk/cpp").ProviderPath
    $bin = New-Item -ItemType Directory -Force -Path "$PSScriptRoot/Cpp/bin/$Configuration"
    [string[]]$flags = if ($Configuration -eq 'Release') { '/O2' } else { '/Od', '/Z7' }
    Push-Location -LiteralPath $bin.FullName
    try {
        & cl.exe /nologo /std:c++20 /EHsc /utf-8 /DNOMINMAX /W4 @flags "/I$sdk" `
            "$PSScriptRoot/Cpp/main.cpp" "$sdk/Report.cpp" /Fe:artsreport-cpp.exe /link ole32.lib
        if ($LASTEXITCODE -ne 0) { throw 'C++ 示例构建失败。' }
    } finally { Pop-Location }

    & (Join-Path $bin.FullName 'artsreport-cpp.exe') $library $PSScriptRoot $output
    if ($LASTEXITCODE -ne 0) { throw "C++ 示例运行失败，退出码为 $LASTEXITCODE" }
}

if ($Language -ne 'Cpp') {
    $cargoProfile = if ($Configuration -eq 'Release') { 'release' } else { 'dev' }
    # 进入项目目录后，Cargo 才能读取本机为这个示例设置的依赖源。
    Push-Location -LiteralPath "$PSScriptRoot/Rust"
    try {
        & cargo run --locked --profile $cargoProfile -- $library $PSScriptRoot $output
    } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw "Rust 示例运行失败，退出码为 $LASTEXITCODE" }
}
