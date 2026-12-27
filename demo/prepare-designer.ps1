param([string]$OutputDirectory = (Join-Path $PSScriptRoot '../.artifacts/desktop-ui/designer-assets'))
$ErrorActionPreference = 'Stop'
$projectPath = Join-Path $PSScriptRoot '../src/ArtsReport.Designer.WebAssembly/ArtsReport.Designer.WebAssembly.csproj'
# 单独发布 WASM，避免 Windows RID 和自包含属性传入浏览器工程。
& dotnet publish $projectPath -c Release -o $OutputDirectory --artifacts-path (Join-Path $PSScriptRoot "../.artifacts/desktop-ui/designer-build") -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw "设计器发布失败，退出码：$LASTEXITCODE" }
