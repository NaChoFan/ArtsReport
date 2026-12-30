param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [string]$NativeDirectory,
    [string]$DesktopHostDirectory,
    [string]$SdkDirectory = "$PSScriptRoot/../../sdk",
    [switch]$CompileOnly
)
$ErrorActionPreference = 'Stop'
if (!$CompileOnly -and [string]::IsNullOrWhiteSpace($NativeDirectory)) { throw '必须显式指定已验证的 NativeDirectory，不再自动选择历史 DLL。' }
$outputPath = [IO.Path]::GetFullPath($OutputDirectory, $PWD.Path)
$cpp = (Resolve-Path -LiteralPath (Join-Path $SdkDirectory 'cpp')).ProviderPath
if (!$CompileOnly) {
    $nativePath = [IO.Path]::GetFullPath($NativeDirectory, $PWD.Path)
    foreach ($file in @('ArtsReportPrint.dll', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $nativePath $file))) { throw "Missing Native dependency: $file" }
    }
}
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw 'MSVC x64 C++ tools are required.' }
$developerCommand = Join-Path $installation 'Common7/Tools/VsDevCmd.bat'
$environmentLines = & cmd.exe /d /s /c "`"$developerCommand`" -arch=x64 -host_arch=x64 >nul && set"
if ($LASTEXITCODE -ne 0) { throw 'Failed to initialize MSVC environment.' }
foreach ($line in $environmentLines) {
    $separator = $line.IndexOf('=')
    if ($separator -gt 0) { [Environment]::SetEnvironmentVariable($line.Substring(0, $separator), $line.Substring($separator + 1), 'Process') }
}
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
Push-Location $outputPath
try {
    $common = @('/nologo', '/std:c++20', '/EHsc', '/utf-8', '/MT', '/W3', '/DUNICODE', '/D_UNICODE', '/DNOMINMAX', '/D_WIN32_WINNT=0x0A00')
    $cppwinrt = Join-Path $env:WindowsSdkDir "Include/$($env:WindowsSDKVersion.TrimEnd('\'))/cppwinrt"
    & rc.exe /nologo /I $PSScriptRoot /fo ReportDialog.res (Join-Path $PSScriptRoot 'ReportDialog.rc')
    if ($LASTEXITCODE -ne 0) { throw 'C++ 资源布局编译失败。' }
    & cl.exe @common "/I$cppwinrt" "/I$cpp" (Join-Path $PSScriptRoot 'main.cpp') (Join-Path $cpp 'Report.cpp') (Join-Path $cpp 'ProductWindow.cpp') 'ReportDialog.res' '/Fe:Demo.Cpp.exe' /link /MANIFEST:EMBED "/MANIFESTINPUT:$PSScriptRoot/app.manifest" /SUBSYSTEM:WINDOWS windowsapp.lib comdlg32.lib user32.lib ole32.lib
    if ($LASTEXITCODE -ne 0) { throw 'C++ native preview build failed.' }
} finally { Pop-Location }
if ($CompileOnly) { return }
foreach ($file in @('ArtsReportPrint.dll', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll')) {
    Copy-Item -LiteralPath (Join-Path $nativePath $file) -Destination (Join-Path $outputPath $file) -Force
}
# 设计器可以改写演示副本，重新构建时保留用户保存的内容。
$template = Join-Path $outputPath 'hello.artsreport.json'
if (!(Test-Path -LiteralPath $template)) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'hello.artsreport.json') -Destination $template
}
Get-FileHash -LiteralPath (Join-Path $outputPath 'ArtsReportPrint.dll') -Algorithm SHA256 | Format-List | Out-File (Join-Path $outputPath 'native-library-sha256.txt')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination (Join-Path $outputPath 'README.md') -Force
if (![string]::IsNullOrWhiteSpace($DesktopHostDirectory)) {
    $hostInput = (Resolve-Path -LiteralPath $DesktopHostDirectory).ProviderPath
    if (!(Test-Path -LiteralPath (Join-Path $hostInput 'ArtsReport.DesktopHost.exe') -PathType Leaf)) {
        throw '缺少正式 DesktopHost 产品入口，不能以 Demo.Wpf.exe 代替。'
    }
    Import-Module (Join-Path $PSScriptRoot '../../scripts/ReleasePackage.psm1') -Force
    Get-ReleaseSnapshot -Directory $hostInput | Out-Null
    $hostTarget = Join-Path $outputPath 'DesktopHost'
    if (Test-Path -LiteralPath $hostTarget) { throw 'DesktopHost 目标已存在，请使用新输出目录，避免混用产品版本。' }
    New-Item -ItemType Directory -Path $hostTarget | Out-Null
    Get-ChildItem -LiteralPath $hostInput -Force | Copy-Item -Destination $hostTarget -Recurse -Force
}
Write-Output "C++ demo published: $outputPath"
