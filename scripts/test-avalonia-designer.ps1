#requires -Version 7.4
<#
.SYNOPSIS
从 Avalonia 的发布目录加载实际的桌面静态服务，验证精简或全量设计器资源。
.DESCRIPTION
仅在本地回环端口短暂提供指定的 designer 静态文件。请传入自己构建的程序集和资源。
打包 Avalonia 专用的 ArtsReport.Designer.Assets 时，给 dotnet pack 增加 -p:ArtsReportCompactDesigner=true，
并为精简资源和引用它的 ArtsReport.Avalonia 分配同一个独立预发布版本号。WPF、WinForms 和 Web 共用的
正式发行包仍按 scripts/pack-nuget.ps1 的默认设置生成完整资源。建议使用干净的输出目录，以免混入旧副本。
不创建窗口，不读模板。资源、哈希、MIME 和分段下载由 validate-designer-assets.ps1 校验。
.EXAMPLE
dotnet build src/ArtsReport.Avalonia -c Release -p:ArtsReportCompactDesigner=true
./scripts/test-avalonia-designer.ps1 -OutputDirectory src/ArtsReport.Avalonia/bin/Release/net8.0 -Compact
.EXAMPLE
./scripts/test-avalonia-designer.ps1 -OutputDirectory ./publish -DesignerRoot ./wwwroot
#>
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$DesignerRoot,
    [switch]$Compact
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$binary = (Resolve-Path -LiteralPath (Join-Path $OutputDirectory 'ArtsReport.Avalonia.dll')).ProviderPath
if (!$DesignerRoot) { $DesignerRoot = Join-Path $OutputDirectory 'designer' }
$root = (Resolve-Path -LiteralPath $DesignerRoot).ProviderPath
if ($Compact) {
    $framework = Join-Path $root '_framework'
    if (!(Test-Path -LiteralPath (Join-Path $framework 'dotnet.native.wasm.br'))) { throw '缺少压缩版 WASM 运行时。' }
    foreach ($file in Get-ChildItem -LiteralPath $framework -File -Recurse) {
        if ($file.Extension -eq '.gz' -or (Test-Path -LiteralPath ($file.FullName + '.br'))) {
            throw "精简目录中仍有重复资源或 gzip 副本 $($file.FullName)"
        }
    }
}

# 用独立加载上下文避免在同一 PowerShell 会话里复用上次构建的程序集。
$context = [System.Runtime.Loader.AssemblyLoadContext]::new('DesignerTest', $true)
try {
    $assembly = $context.LoadFromAssemblyPath($binary)
    $serverType = $assembly.GetType('ArtsReport.Avalonia.Hosting.LocalDesignerServer', $true)
    $ctor = $serverType.GetConstructor([Reflection.BindingFlags]'Instance,NonPublic', $null, [type[]]@([string]), $null)
    $server = $ctor.Invoke([object[]]@($root))
    try {
        $origin = $serverType.GetProperty('Address', [Reflection.BindingFlags]'Instance,NonPublic,Public').GetValue($server).GetLeftPart([UriPartial]::Authority)
        & (Join-Path $PSScriptRoot 'validate-designer-assets.ps1') -BaseUrl $origin
    }
    finally { $null = $server.DisposeAsync().AsTask().GetAwaiter().GetResult() }
}
finally { $context.Unload() }
