# 仅在无密钥、无写入凭据的构建任务中运行，测试包不触发正式发布。
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Get-Location).Path
$destination = Join-Path (Split-Path $root) 'package'
$results = Join-Path (Split-Path $root) 'test-results'

node --test 'tests/demo/*.test.mjs' 'tests/designer-js/*.test.mjs'

# ProductTests 是独立的桌面程序，不能用 dotnet test 的退出码判断它们是否通过。
$suites = 'ArtsReport.Tests', 'ArtsReport.AspNetCore.Tests', 'ArtsReport.Web.FastReport.Tests', 'Demo.Integration.Tests'
foreach ($suite in $suites) {
    dotnet test "tests/$suite/$suite.csproj" -c Release -m:1 --logger "trx;LogFileName=$suite.trx" --results-directory $results
    $report = [xml](Get-Content -Raw -LiteralPath "$results/$suite.trx")
    $counters = $report.TestRun.ResultSummary.Counters
    if ([int]$counters.executed -eq 0 -or [int]$counters.failed -gt 0) { throw "No passing test run for $suite" }
}

dotnet publish $env:PILOT_PROJECT -c Release -m:1 -r win-x64 --self-contained true -o $destination "-p:InformationalVersion=$env:VERSION_ID"
foreach ($file in 'ArtsReport.Desktop.exe', 'wwwroot/index.html', 'wwwroot/_framework/blazor.boot.json', 'wwwroot/_framework/dotnet.native.wasm') {
    if (!(Test-Path -LiteralPath "$destination/$file" -PathType Leaf)) { throw "Missing package file: $file" }
}
Copy-Item -LiteralPath LICENSE -Destination $destination
Copy-Item -LiteralPath scripts/notices/Designer.txt -Destination "$destination/Designer-NOTICES.txt"
$status = '4 个 .NET 测试项目和设计器、示例 JavaScript 测试通过'
@("版本 $env:VERSION_ID", "构建 $env:RUN_URL", $status) | Set-Content -LiteralPath "$destination/BUILD.txt" -Encoding utf8
Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value 'tests=测试已通过' -Encoding utf8
