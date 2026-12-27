param(
    [ValidateSet('WinForms', 'Wpf', 'Avalonia', 'Web', 'Smoke', 'QuickStart')]
    [string]$Demo = 'Web',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$Example
)
$ErrorActionPreference = 'Stop'
# 首次运行从当前源码生成本地包，之后与 IDE 复用同一版本。
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'packages/Current.props'))) {
    & (Join-Path $PSScriptRoot '../scripts/pack-nuget.ps1')
}
$projectPath = Join-Path $PSScriptRoot "$Demo/Demo.$Demo.csproj"
if ($Example -and $Demo -ne 'Smoke') { throw '请使用 ./demo/run.ps1 Smoke -Example list 查看可选示例。' }
& dotnet run --project $projectPath -c $Configuration --no-launch-profile -- @(
    if ($Example) { $Example }
)
if ($LASTEXITCODE -ne 0) { throw "Demo 运行失败，退出码：$LASTEXITCODE" }
