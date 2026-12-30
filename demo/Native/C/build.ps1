[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RuntimeDirectory,
    [string]$SdkDirectory = "$PSScriptRoot/../../../sdk"
)
$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path -LiteralPath $RuntimeDirectory).Path
$include = (Resolve-Path -LiteralPath "$SdkDirectory/c/include").Path
if (!(Test-Path "$dir/ArtsReport.Runtime.dll")) { throw '请选择 AOT 或 JIT 运行时目录。' }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw '需要 Visual Studio C++ 生成工具。' }
if ($env:VSCMD_ARG_TGT_ARCH -ne 'x64' -or !(Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    & "$vs/Common7/Tools/Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
}
$work = New-Item -ItemType Directory -Path "$PSScriptRoot/../../../.artifacts/native-c/$([guid]::NewGuid().ToString('N'))"
Push-Location $work.FullName
try {
    # 未发布静态导入库时，从同版头文件的公开函数生成 MSVC 导入库。
    $exports = foreach ($line in Get-Content "$include/artsreport_runtime.h") {
        if ($line -match '^AR_EXPORT int (?:AR_CALL )?(ar_\w+)\(') { $Matches[1] }
    }
    if ($exports.Count -ne 14) { throw '请检查 C 头文件和运行库版本。' }
    @('LIBRARY ArtsReport.Runtime.dll','EXPORTS') + $exports | Set-Content runtime.def -Encoding ascii
    & lib.exe /nologo /def:runtime.def /machine:x64 /out:runtime.lib
    if ($LASTEXITCODE) { throw 'C 接口导入库生成失败。' }
    & cl.exe /nologo /TC /std:c17 /MT /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS /W4 "/I$include" "$PSScriptRoot/main.c" "/Fe:$dir/SalesC.exe" /link runtime.lib /MANIFEST:EMBED "/MANIFESTINPUT:$PSScriptRoot/../Rust/app.manifest"
    if ($LASTEXITCODE) { throw 'C 示例编译失败。' }
} finally { Pop-Location }
