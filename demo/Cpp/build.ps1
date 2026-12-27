param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [string]$NativeDirectory,
    [string]$DesktopHostDirectory
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($NativeDirectory)) { throw '必须显式指定已验证的 NativeDirectory，不再自动选择历史 DLL。' }
$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
$nativePath = [IO.Path]::GetFullPath($NativeDirectory)
foreach ($file in @('ArtsReportPrint.dll', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $nativePath $file))) { throw "Missing Native dependency: $file" }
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
    & rc.exe /nologo /I $PSScriptRoot /fo Explorer.res (Join-Path $PSScriptRoot 'Explorer.rc')
    if ($LASTEXITCODE -ne 0) { throw 'C++ 资源布局编译失败。' }
    & cl.exe @common "/I$cppwinrt" ("/I" + (Join-Path $PSScriptRoot "../../sdk/cpp")) (Join-Path $PSScriptRoot 'main.cpp') (Join-Path $PSScriptRoot '../../sdk/cpp/Report.cpp') (Join-Path $PSScriptRoot '../../sdk/cpp/ProductWindow.cpp') (Join-Path $PSScriptRoot 'Explorer.cpp') (Join-Path $PSScriptRoot 'Examples.cpp') 'Explorer.res' '/Fe:Demo.Cpp.exe' /link /SUBSYSTEM:WINDOWS windowsapp.lib gdiplus.lib shlwapi.lib comdlg32.lib user32.lib gdi32.lib ole32.lib shell32.lib
    if ($LASTEXITCODE -ne 0) { throw 'C++ native preview build failed.' }
} finally { Pop-Location }
foreach ($file in @('ArtsReportPrint.dll', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll')) {
    Copy-Item -LiteralPath (Join-Path $nativePath $file) -Destination (Join-Path $outputPath $file) -Force
}
$templateOutput = Join-Path $outputPath 'templates'
New-Item -ItemType Directory -Path $templateOutput -Force | Out-Null
foreach ($template in @('sales.artsreport.json', 'sales.artsreport.xml', 'sales.frx')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../templates/$template") -Destination $templateOutput -Force
}
$libraryHash = (Get-FileHash -LiteralPath (Join-Path $outputPath 'ArtsReportPrint.dll') -Algorithm SHA256).Hash
Set-Content -LiteralPath (Join-Path $outputPath 'native-library-sha256.txt') -Value "$libraryHash  ArtsReportPrint.dll" -Encoding ascii
if (![string]::IsNullOrWhiteSpace($DesktopHostDirectory)) {
    $hostInput = (Resolve-Path -LiteralPath $DesktopHostDirectory).ProviderPath
    if (!(Test-Path -LiteralPath (Join-Path $hostInput 'ArtsReport.DesktopHost.exe') -PathType Leaf)) {
        throw '缺少正式 DesktopHost 产品入口，不能以 Demo.Wpf.exe 代替。'
    }
    $module = Join-Path $PSScriptRoot '../../scripts/ReleasePackage.psm1'
    if (!(Test-Path -LiteralPath $module)) { $module = Join-Path $PSScriptRoot '../../tools/ReleasePackage.psm1' }
    Import-Module $module -Force
    Get-ReleaseSnapshot -Directory $hostInput | Out-Null
    $hostTarget = Join-Path $outputPath 'DesktopHost'
    if (Test-Path -LiteralPath $hostTarget) { throw 'DesktopHost 目标已存在，请使用新输出目录，避免混用产品版本。' }
    New-Item -ItemType Directory -Path $hostTarget | Out-Null
    Get-ChildItem -LiteralPath $hostInput -Force | Copy-Item -Destination $hostTarget -Recurse -Force
}
Write-Output "C++ demo published: $outputPath"
