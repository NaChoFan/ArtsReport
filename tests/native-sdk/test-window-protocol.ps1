param([Parameter(Mandatory=$true)][string]$OutputDirectory, [Parameter(Mandatory=$true)][string]$NativeDirectory)
$ErrorActionPreference='Stop'
$output=[IO.Path]::GetFullPath($OutputDirectory)
$native=(Resolve-Path -LiteralPath (Join-Path $NativeDirectory 'ArtsReportPrint.dll')).ProviderPath
$sdk=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../sdk/cpp'))
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$installation){throw '缺少MSVC。'}
$developerCommand=Join-Path $installation 'Common7/Tools/VsDevCmd.bat'
$lines=& cmd.exe /d /s /c "`"$developerCommand`" -arch=x64 -host_arch=x64 >nul && set"
if($LASTEXITCODE -ne 0){throw 'MSVC环境初始化失败。'}
foreach($line in $lines){$index=$line.IndexOf('=');if($index -gt 0){[Environment]::SetEnvironmentVariable($line.Substring(0,$index),$line.Substring($index+1),'Process')}}
New-Item -ItemType Directory -Path $output -Force|Out-Null
$cppwinrt=Join-Path $env:WindowsSdkDir "Include/$($env:WindowsSDKVersion.TrimEnd('\'))/cppwinrt"
Push-Location $output
try{
 $common=@('/nologo','/std:c++20','/EHsc','/utf-8','/MT','/W3','/DUNICODE','/D_UNICODE','/DNOMINMAX','/D_WIN32_WINNT=0x0A00')
 & cl.exe @common (Join-Path $PSScriptRoot 'WindowProtocolFakeHost.cpp') '/Fe:FakeHost.exe'
 if($LASTEXITCODE -ne 0){throw '故障替身构建失败。'}
 & cl.exe @common "/I$cppwinrt" "/I$sdk" '/DARTSREPORT_TESTING' '/DARTSREPORT_WINDOW_STARTUP_MS=400' '/DARTSREPORT_WINDOW_DRAIN_MS=400' '/DARTSREPORT_WINDOW_CANCEL_MS=400' (Join-Path $PSScriptRoot 'WindowProtocolTests.cpp') (Join-Path $sdk 'Report.cpp') (Join-Path $sdk 'ProductWindow.cpp') '/Fe:WindowProtocolTests.exe' /link windowsapp.lib ole32.lib user32.lib
 if($LASTEXITCODE -ne 0){throw '协议回归程序构建失败。'}
 foreach($mode in @('not-reading','late-eof','early-exit','broken','ready-only','duplicate-final','exit-mismatch','saved-failed','saved-unavailable','saved-canceled')){
  New-Item -ItemType Directory -Path (Join-Path $output $mode) -Force|Out-Null
  Copy-Item -LiteralPath (Join-Path $output 'FakeHost.exe') -Destination (Join-Path $output "$mode/FakeHost.exe") -Force
 }
 & (Join-Path $output 'WindowProtocolTests.exe') $native $output
 if($LASTEXITCODE -ne 0){throw 'C++产品窗口故障回归失败。'}
}finally{Pop-Location}
