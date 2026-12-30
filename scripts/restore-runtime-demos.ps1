# 用锁定版本的 NuGet SDK 同时编译 C++ 与 Rust。默认关闭脚本，两个运行时放进独立目录。
[CmdletBinding()]
param(
    [ValidateSet('AOT','JIT','Both')][string]$Mode = 'Both',
    [switch]$EnableScripts,
    [string]$OutputDirectory,
    [string]$ConfigFile,
    [switch]$RuntimeOnly,
    [string]$NativeFeed,
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$NativeRuntimeVersion
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/..").Path
$project = "$repo/demo/Native/RuntimePackages.csproj"
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.RuntimeVersion
$work = "$repo/.artifacts/runtime-demos/$([guid]::NewGuid().ToString('N'))"
if (!$OutputDirectory) { $OutputDirectory = "$work/apps" }
$out = [IO.Path]::GetFullPath($OutputDirectory, $PWD.Path)
$modes = if ($Mode -eq 'Both') { 'AOT','JIT' } else { @($Mode.ToUpperInvariant()) }
foreach ($kind in $modes) {
    if (Test-Path -LiteralPath "$out/$kind") { throw "$out/$kind 已存在。请指定新目录以保留已有模板，避免混合依赖。" }
}
if (!$NativeRuntimeVersion) { $NativeRuntimeVersion = $version }
$installHost = $EnableScripts -and 'AOT' -in $modes
if (!$ConfigFile) { $ConfigFile = "$repo/demo/NuGet.Config" }
$cache = "$work/packages"
$additional = @()
if ($NativeFeed) {
    $feed = (Resolve-Path -LiteralPath $NativeFeed).Path
    if (!(Test-Path -LiteralPath "$feed/ArtsReport.Runtime.WinX64.$NativeRuntimeVersion.nupkg")) { throw '本地源中缺少指定版本的原生运行时。' }
    $additional = @("-p:RestoreAdditionalProjectSources=$feed")
}
& dotnet restore $project @additional --configfile $ConfigFile --packages $cache --artifacts-path "$work/restore" "-p:InstallScriptHost=$installHost" "-p:NativeRuntimeVersion=$NativeRuntimeVersion" --nologo
if ($LASTEXITCODE) { throw 'NuGet 还原失败。' }
$runtime = "$cache/artsreport.runtime.winx64/$NativeRuntimeVersion"
$designer = "$cache/artsreport.designer.assets/$version/tools/designer"
$scriptHost = "$cache/artsreport.integration/$version/tools/ScriptHost/win-x64"
if (!(Test-Path "$designer/_framework/blazor.boot.json")) { throw '缺少 WASM 设计器。' }
if ($installHost -and !(Test-Path "$scriptHost/ArtsReport.ScriptHost.exe")) { throw '缺少 AOT 脚本宿主。' }
if (!$RuntimeOnly) {
    & "$PSScriptRoot/build-runtime-demos.ps1" -SdkDirectory "$runtime/tools/sdk" -OutputDirectory "$work/exe"
}
foreach ($kind in $modes) {
    $folder = if ($kind -eq 'AOT') { 'aot' } elseif ($EnableScripts) { 'jit' } else { 'jit-base' }
    $target = "$out/$kind"
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    Get-ChildItem -LiteralPath "$runtime/tools/$folder" | Copy-Item -Destination $target -Recurse
    if ($RuntimeOnly) {
        Copy-Item -LiteralPath "$repo/demo/Native/hello.artsreport.json","$repo/demo/Native/items.json" -Destination $target
    } else {
        Get-ChildItem -LiteralPath "$work/exe" -File | Copy-Item -Destination $target
    }
    Copy-Item -LiteralPath "$runtime/notices",$designer -Destination $target -Recurse
    if ($kind -eq 'AOT' -and $installHost) { Copy-Item -LiteralPath $scriptHost -Destination "$target/ScriptHost" -Recurse }
    if ($RuntimeOnly) { Write-Host "$kind  $target" }
    else { Write-Host "$kind  $target/Demo.Cpp.exe  $target/artsreport-rust.exe" }
}
Write-Host "NuGet SDK  $runtime/tools/sdk"
