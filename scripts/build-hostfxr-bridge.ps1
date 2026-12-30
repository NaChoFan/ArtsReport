param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$HostPack,
    [ValidateSet("x64","x86")][string]$Architecture = "x64"
)
$ErrorActionPreference = 'Stop'
$target = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$include = (Resolve-Path "$PSScriptRoot/../sdk/c/include").Path
$source = (Resolve-Path "$PSScriptRoot/../src/ArtsReport.Runtime/Hosting/HostBridge.cpp").Path
if (!$HostPack) {
    $dotnet = Split-Path (Get-Command dotnet).Source
    $pack = Get-ChildItem "$dotnet/packs/Microsoft.NETCore.App.Host.win-$Architecture" -Directory -Filter '8.0.*' |
        Where-Object Name -Match '^8\.0\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$pack) { throw '需要安装对应架构的 .NET 8 Host Pack。' }
    $HostPack = Join-Path $pack.FullName "runtimes/win-$Architecture/native"
}
$native = (Resolve-Path -LiteralPath $HostPack).Path
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw '需要 MSVC x86/x64 工具。' }
$lines = & cmd.exe /d /s /c "`"$vs\Common7\Tools\VsDevCmd.bat`" -arch=$Architecture -host_arch=x64 >nul && set"
if ($LASTEXITCODE) { throw 'MSVC 环境初始化失败。' }
foreach ($line in $lines) {
    $p = $line.IndexOf('=')
    if ($p -gt 0) { [Environment]::SetEnvironmentVariable($line.Substring(0,$p),$line.Substring($p+1),'Process') }
}
$build = (New-Item -ItemType Directory -Path "$target/../bridge-obj-$Architecture" -Force).FullName
Push-Location $build
try {
    $link = @()
    if ($Architecture -eq 'x86') {
        # 当前 ABI 只传 32 位整数和指针，每个参数在 x86 栈上都占 4 字节。
        $exports = foreach ($line in Get-Content "$include/artsreport_runtime.h") {
            if ($line -match '^AR_EXPORT int AR_CALL (ar_\w+)\((.*)\);') {
                $name = $Matches[1]
                $bytes = if ($Matches[2] -eq 'void') { 0 } else { 4 * ($Matches[2] -split ',').Count }
                "    $name=_$name@$bytes"
            }
        }
        if ($exports.Count -ne 14) { throw 'C 接口数量发生变化，请核对 x86 调用约定。' }
        @('LIBRARY ArtsReport.Runtime.dll','EXPORTS') + $exports | Set-Content runtime.def -Encoding ascii
        $link = @('/DEF:runtime.def')
    }
    & cl.exe /nologo /LD /O2 /MT /std:c++20 /EHsc /utf-8 /W4 /wd4191 /DNETHOST_USE_AS_STATIC "/I$include" "/I$native" $source "$native/libnethost.lib" advapi32.lib /link "/OUT:$target/ArtsReport.Runtime.dll" /IMPLIB:ArtsReport.Runtime.lib @link
    if ($LASTEXITCODE) { throw 'hostfxr 桥接库编译失败。' }
} finally { Pop-Location }
