# 在 Windows x64 上用同一个 Native AOT 发布目录验证两种语言。全程只生成本地文件。
param([Parameter(Mandatory)][string]$NativeDirectory)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$demo = (Resolve-Path -LiteralPath "$PSScriptRoot/../../demo/Native").ProviderPath
$library = (Resolve-Path -LiteralPath "$NativeDirectory/ArtsReportPrint.dll").ProviderPath
$work = Join-Path $PSScriptRoot "../../.artifacts/native-sales/$([guid]::NewGuid())/销售 清单"
& "$demo/run.ps1" -NativeDirectory $NativeDirectory -OutputDirectory $work

# 单独准备错误输入，不能修改示例原件。验证第二行缺少金额时不会输出低估的合计。
Copy-Item -LiteralPath "$demo/hello.artsreport.json" -Destination $work
$items = Get-Content -Raw -LiteralPath "$demo/items.json" | ConvertFrom-Json
$items[1].PSObject.Properties.Remove('Amount')
$items | ConvertTo-Json | Set-Content -LiteralPath "$work/items.json" -Encoding utf8BOM

$target = if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { "$demo/Rust/target" }
foreach ($language in 'cpp', 'rust') {
    $caption = if ($language -eq 'cpp') { 'C++' } else { 'Rust' }
    $program = if ($language -eq 'cpp') { "$demo/Cpp/bin/Release/artsreport-cpp.exe" } else { "$target/release/artsreport-rust.exe" }
    $html = Get-Content -LiteralPath "$work/sales-$language.html" -Raw -Encoding utf8
    $text = [Net.WebUtility]::HtmlDecode(($html -replace '(?s)<head>.*?</head>', '' -replace '<[^>]+>', ' ' -replace '\s+', ' ')).Trim()
    if ($text -cne "销售清单 · $caption 商品 数量 金额（元） 精装笔记本 2 30.00 中性签字笔 3 12.00 合计 5 42.00") {
        throw "$caption 的标题、明细或合计不符。实际为 $text"
    }
    $bytes = [IO.File]::ReadAllBytes("$work/sales-$language.pdf")
    if ($bytes.Length -lt 5 -or [Text.Encoding]::ASCII.GetString($bytes, 0, 5) -ne '%PDF-') {
        throw "$caption 未输出 PDF。"
    }

    $failure = & $program $library $work "$work/invalid" 2>&1
    if ($LASTEXITCODE -eq 0 -or "$failure" -notmatch 'Items.*2.*Amount' -or (Test-Path "$work/invalid/sales-$language.*")) {
        throw "$caption 没有按预期拒绝错误数据。$failure"
    }
    $failure = & $program $library $demo $work 2>&1
    if ($LASTEXITCODE -eq 0 -or "$failure" -notmatch '文件已存在') { throw "$caption 未阻止重复写入。$failure" }
    Write-Output "$caption 销售清单验证通过。"
}

# 最后一次原生命令故意触发文件冲突，向外层脚本返回整个测试的结果。
exit 0
