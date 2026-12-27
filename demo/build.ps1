param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
# 源码仓库重新打包，独立交付目录复用随附的 NuGet 源。
$packScript = Join-Path $PSScriptRoot '../scripts/pack-nuget.ps1'
if (Test-Path -LiteralPath $packScript) { & $packScript }
& dotnet build (Join-Path $PSScriptRoot 'ArtsReport.Demos.slnx') -c $Configuration -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw 'Demo统一构建失败。' }
