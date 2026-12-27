param([Parameter(Mandatory = $true)][string]$ApplicationDll, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$application = (Resolve-Path -LiteralPath $ApplicationDll).Path
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$template = Join-Path $repository 'demo/templates/sales.artsreport.json'
$data = Join-Path $PSScriptRoot 'orders.json'
# 每次创建独立验证目录，不覆盖旧发布包/用户模板，也不删除其他会话文件。
if ($OutputDirectory) { $output = [IO.Path]::GetFullPath($OutputDirectory) }
else {
    if (Test-Path -LiteralPath (Join-Path $repository 'delivery-manifest.json')) { throw '交付包验证必须指定包外的新OutputDirectory，避免污染已封装文件集。' }
    $output = Join-Path $repository ('.artifacts/integration-check/' + [Guid]::NewGuid().ToString('N'))
}
if (Test-Path -LiteralPath $output) { throw '验证输出目录已存在，请使用新的隔离目录。' }
if ((Test-Path -LiteralPath (Join-Path $repository 'delivery-manifest.json')) -and $output.StartsWith($repository + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw '验证输出不能位于交付包内。' }
New-Item -ItemType Directory -Path $output | Out-Null

function Invoke-Check([string[]]$Arguments, [int]$ExpectedExit) {
    if ([IO.Path]::GetExtension($application) -eq '.exe') { & $application @Arguments }
    else { & dotnet $application @Arguments }
    if ($LASTEXITCODE -ne $ExpectedExit) { throw "CLI退出码应为$ExpectedExit，实际$LASTEXITCODE。" }
}
function Assert-ZipPart([string]$Path, [string]$Part) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try { if ($null -eq $zip.GetEntry($Part)) { throw "输出缺少必要部件：$Part" } }
    finally { $zip.Dispose() }
}

foreach ($format in @('html','pdf','xlsx','docx','csv','svg','png')) {
    $path = Join-Path $output "sales.$format"
    Invoke-Check @($template, $data, 'Items', $path) 0
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { throw "输出缺失：$format" }
}
foreach ($format in @('html','csv')) {
    $content = [IO.File]::ReadAllText((Join-Path $output "sales.$format"))
    foreach ($expected in @('接入样例商品甲','接入样例商品乙','9007199254740993.25')) {
        if (!$content.Contains($expected)) { throw "$format缺少预期业务值或精度不符。" }
    }
}
Assert-ZipPart (Join-Path $output 'sales.xlsx') 'xl/workbook.xml'
Assert-ZipPart (Join-Path $output 'sales.docx') 'word/document.xml'
$pdf = [IO.File]::ReadAllBytes((Join-Path $output 'sales.pdf'))
if ([Text.Encoding]::ASCII.GetString($pdf, 0, 5) -ne '%PDF-') { throw 'PDF签名不符。' }
$png = [IO.File]::ReadAllBytes((Join-Path $output 'sales.png'))
if ([BitConverter]::ToString($png[0..7]) -ne '89-50-4E-47-0D-0A-1A-0A') { throw 'PNG签名不符。' }
[xml]$svg = [IO.File]::ReadAllText((Join-Path $output 'sales.svg'))
if ($svg.DocumentElement.LocalName -ne 'svg') { throw 'SVG根节点不符。' }

# 失败也必须是真实验证：不存在的源、坏正文、坏模板、后缀和参数错误均不能产生新文件。
foreach ($case in @(
    @{ Template = $template; Data = $data; Source = 'NotRegistered'; Name = 'unknown-source.pdf' },
    @{ Template = $template; Data = (Join-Path $PSScriptRoot 'Program.cs'); Source = 'Items'; Name = 'bad-data.pdf' },
    @{ Template = $data; Data = $data; Source = 'Items'; Name = 'bad-template.pdf' },
    @{ Template = $template; Data = $data; Source = 'Items'; Name = 'unsupported.zip' }
)) {
    $path = Join-Path $output $case.Name
    Invoke-Check @($case.Template, $case.Data, $case.Source, $path) 1
    if (Test-Path -LiteralPath $path) { throw '失败场景不应生成输出文件。' }
}
$existing = Join-Path $output 'sales.html'
$before = (Get-FileHash -LiteralPath $existing -Algorithm SHA256).Hash
Invoke-Check @($template, $data, 'Items', $existing) 1
if ((Get-FileHash -LiteralPath $existing -Algorithm SHA256).Hash -ne $before) { throw '失败覆盖检查修改了已有结果。' }
Invoke-Check @() 2
Write-Output "13个CLI场景通过，7种输出；金额/基础部件/失败不落盘/不覆盖通过。未枚举设备、未调用打印。"
Write-Output "验证目录：$output"
