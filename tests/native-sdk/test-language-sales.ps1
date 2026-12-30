[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RuntimeDirectory,
    [Parameter(Mandatory)][ValidateSet('C','CSharp','Java','Go','Python','Node','Delphi')][string[]]$Language,
    [string]$SdkDirectory = "$PSScriptRoot/../../sdk",
    [switch]$EnableScripts,
    [string]$NativeSdkFeed,
    [string]$PackageSource
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$actions = @('pdf','html')
if ($EnableScripts) { $actions += 'script' }
$options = @{ RuntimeDirectory=$RuntimeDirectory; SdkDirectory=$SdkDirectory; Action=$actions }
if ($NativeSdkFeed) { $options.NativeSdkFeed = $NativeSdkFeed }
if ($PackageSource) { $options.PackageSource = $PackageSource }
$run = "$repo/.artifacts/sales-tests/$([guid]::NewGuid().ToString('N'))"
foreach ($name in $Language) {
    $out = "$run/$name"
    $result = & "$repo/demo/Native/run-sample.ps1" -Language $name @options -OutputDirectory $out
    if ($EnableScripts -and '42' -notin @($result)) { throw "$name 脚本结果不符。" }
    $prefix = "$out/sales-" + $name.ToLowerInvariant()
    $pdf = [IO.File]::ReadAllBytes("$prefix.pdf")
    if ($pdf.Length -lt 1000 -or [Text.Encoding]::ASCII.GetString($pdf,0,5) -ne '%PDF-') { throw "$name PDF 无效。" }
    $html = [IO.File]::ReadAllText("$prefix.html")
    $text = [Net.WebUtility]::HtmlDecode(($html -replace '<[^>]+>',' ')) -replace '\s+', ' '
    $title = switch ($name) { 'CSharp' { 'C#' } 'Node' { 'Node.js' } default { $name } }
    if (!$text.Contains("销售清单 · $title 商品") -or !$text.Contains('精装笔记本 2 30.00 中性签字笔 3 12.00 合计 5 42.00')) {
        throw "$name 的标题、数据或合计不符。"
    }
    Write-Output "通过 $name $actions $($pdf.Length) 字节"
}
