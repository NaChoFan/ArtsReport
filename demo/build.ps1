param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
& dotnet build (Join-Path $PSScriptRoot 'ArtsReport.Demos.slnx') -c $Configuration -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw 'Demo统一构建失败。' }
