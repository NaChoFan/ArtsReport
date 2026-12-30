# Windows x64 双运行时单独打包。托管包、ScriptHost 与 WASM 静态资源由 pack-nuget.ps1 生成。
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    [Parameter(Mandatory)][string]$DesignerRoot,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$BuildDirectory,
    [switch]$ReusePublish
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/..").Path
$assets = (Resolve-Path -LiteralPath $DesignerRoot).Path
if (!(Test-Path "$assets/wwwroot/_framework/blazor.boot.json")) { throw 'DesignerRoot 须为包含 wwwroot 的设计器发布根目录。' }
$feed = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
if (!$BuildDirectory) { $BuildDirectory = "$repo/.artifacts/runtime/$([guid]::NewGuid().ToString('N'))" }
$work = (New-Item -ItemType Directory -Force -Path $BuildDirectory).FullName
$runtime = "$work/runtime"
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
$properties = @("-p:Version=$Version",'-p:EnableSourceControlManagerQueries=false',
    '-p:IncludeSourceRevisionInInformationalVersion=false',"-p:PathMap=$repo=/_/ArtsReport",
    '-p:EnableSourceLink=false','-p:PublishRepositoryUrl=false','-p:RepositoryCommit=',
    '-p:RepositoryType=','-p:SourceRevisionId=','-p:PackageProjectUrl=','-p:RepositoryUrl=')
if (!$ReusePublish) {
    if (Test-Path $runtime) { throw '请使用空的运行时构建目录。' }
    foreach ($kind in 'jit','jit-base','aot') {
        $aot = $kind -eq 'aot'
        $scripts = $kind -ne 'jit-base'
        & dotnet publish "$repo/src/ArtsReport.Runtime/ArtsReport.Runtime.csproj" -c Release -r win-x64 --self-contained "$aot" @properties `
            "-p:ArtsReportRuntimeAot=$aot" "-p:ArtsReportEnableScripts=$scripts" -p:ArtsReportRuntimeDesktop=true `
            "-p:ArtsReportPreparedDesignerRoot=$assets" -p:DebugType=none -p:DebugSymbols=false `
            -p:PublishDocumentationFiles=false -p:CopyOutputSymbolsToPublishDirectory=false `
            --artifacts-path "$work/work/$kind" -o "$runtime/$kind" -m:3 -v:q
        if ($LASTEXITCODE) { throw "$kind 发布失败。" }
    }
    & "$PSScriptRoot/build-hostfxr-bridge.ps1" -OutputDirectory "$runtime/jit"
    Copy-Item -LiteralPath "$runtime/jit/ArtsReport.Runtime.dll" -Destination "$runtime/jit-base/"
}
foreach ($kind in 'jit','jit-base') {
    foreach ($name in 'ArtsReport.Runtime.dll','ArtsReport.Runtime.Managed.dll','ArtsReport.Runtime.Managed.runtimeconfig.json','ArtsReport.Runtime.Managed.deps.json') {
        if (!(Test-Path -LiteralPath "$runtime/$kind/$name")) { throw "$kind 缺少 $name" }
    }
    $deps = Get-Content "$runtime/$kind/ArtsReport.Runtime.Managed.deps.json" -Raw | ConvertFrom-Json -AsHashtable
    if (!$deps.libraries.Contains("ArtsReport.Runtime.Managed/$Version")) { throw "$kind 的版本与 NuGet 包不一致。" }
}
if ((Get-ChildItem "$runtime/jit-base","$runtime/aot" -Filter 'Microsoft.CodeAnalysis*.dll') -or
    !(Test-Path "$runtime/jit/Microsoft.CodeAnalysis.CSharp.Scripting.dll")) { throw '脚本依赖不符。' }

# 附带本次依赖清单、版权归属、包内许可证和第三方声明。重复内容只收录一份。
$deps = Get-Content "$runtime/jit/ArtsReport.Runtime.Managed.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$licenses = [ordered]@{}
$notices = foreach ($entry in $deps.libraries.GetEnumerator()) {
    if ($entry.Value.type -ne 'package') { continue }
    $dir = Join-Path $packages $entry.Value.path
    $nuspec = Get-ChildItem -LiteralPath $dir -Filter '*.nuspec' -File | Select-Object -First 1
    $meta = ([xml](Get-Content $nuspec.FullName -Raw)).package.metadata
    $license = $meta.license.InnerText
    if ($license -ne 'MIT' -and $meta.license.type -ne 'file') { throw "请审阅 $($entry.Key) 的许可证。" }
    "$($entry.Key) - $license - $($meta.copyright)"
    foreach ($file in Get-ChildItem -LiteralPath $dir -File | Where-Object Name -Match '^(LICENSE(\.txt|\.md)?|THIRD-PARTY-NOTICES.txt)$') {
        $hash = (Get-FileHash -LiteralPath $file.FullName).Hash
        if (!$licenses.Contains($hash)) { $licenses[$hash] = "$($entry.Key) / $($file.Name)`n" + [IO.File]::ReadAllText($file.FullName) }
    }
}
$mit = [IO.File]::ReadAllText("$packages/system.collections.immutable/9.0.0/LICENSE.TXT")
New-Item -ItemType Directory -Force -Path "$runtime/notices" | Out-Null
@('ARTSREPORT DESKTOP THIRD-PARTY NOTICES', $notices, $mit, $licenses.Values) |
    ForEach-Object { $_ } | Set-Content "$runtime/notices/Desktop.txt" -Encoding utf8
& dotnet pack "$repo/sdk/runtime/ArtsReport.Runtime.WinX64.csproj" -c Release @properties `
    "-p:RuntimeRoot=$runtime" --artifacts-path "$work/pack" -o "$feed" --nologo -v:minimal
if ($LASTEXITCODE) { throw '原生运行时打包失败。' }
