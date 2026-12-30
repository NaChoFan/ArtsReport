# 统一准备工作目录和工具链。各语言示例只处理一张销售清单和一个动作。
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('C','CSharp','Java','Go','Python','Node','Delphi')][string]$Language,
    [Parameter(Mandatory)][string]$RuntimeDirectory,
    [ValidateSet('pdf','html','preview','design','script','print')][string[]]$Action = @('pdf'),
    [string]$SdkDirectory = "$PSScriptRoot/../../sdk",
    [string]$NativeSdkFeed,
    [string]$PackageSource = 'https://api.nuget.org/v3/index.json',
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$runtime = (Resolve-Path -LiteralPath $RuntimeDirectory).Path
$sdk = (Resolve-Path -LiteralPath $SdkDirectory).Path
if (!(Test-Path "$runtime/ArtsReport.Runtime.dll")) { throw '请指定 AOT 或 JIT 运行目录。' }
if ('print' -in $Action -and $Action.Count -ne 1) { throw '请单独指定 print，每次只提交一份。' }
$build = [IO.Directory]::CreateDirectory("$repo/.artifacts/languages/$([guid]::NewGuid().ToString('N'))").FullName
if (!$OutputDirectory) { $OutputDirectory = "$repo/output/sales-$Language-$(Get-Date -Format yyyyMMdd-HHmmss-fff)" }
$out = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
foreach ($file in 'hello.artsreport.json','items.json') {
    if (!(Test-Path -LiteralPath "$out/$file")) { Copy-Item -LiteralPath "$PSScriptRoot/$file" -Destination $out }
}
$prefix = @()
switch ($Language) {
    'Python' { $exe = 'python'; $prefix = @('-B', "$PSScriptRoot/Python/main.py") }
    'Node'   { $exe = 'node';   $prefix = @("$PSScriptRoot/Node/main.js") }
    'C' {
        & "$PSScriptRoot/C/build.ps1" -RuntimeDirectory $runtime -SdkDirectory $sdk
        $exe = "$runtime/SalesC.exe"
    }
    'Java' {
        & javac --enable-preview --release 21 -encoding UTF-8 -d $build -sourcepath "$sdk/java" "$PSScriptRoot/Java/Sales.java"
        if ($LASTEXITCODE) { throw '需要 JDK 21。' }
        $exe = 'java'
        $prefix = @('--enable-preview','--enable-native-access=ALL-UNNAMED','-cp',$build,'Sales')
    }
    'Go' {
        $exe = "$build/SalesGo.exe"
        # 通过临时模块文件选择包内或源码中的 Go SDK，保持示例的 go.mod 原样。
        $module = (Get-Content "$PSScriptRoot/Go/go.mod" -Raw).Replace('../../../sdk/go', ('"' + $sdk.Replace('\','/') + '/go"'))
        Set-Content "$build/sales.mod" -Value $module -Encoding utf8
        & go -C "$PSScriptRoot/Go" build "-modfile=$build/sales.mod" -o $exe .
        if ($LASTEXITCODE) { throw 'Go 示例编译失败。' }
    }
    'Delphi' {
        if (Get-Command dcc64 -ErrorAction SilentlyContinue) {
            & dcc64 -B "-U$sdk/delphi" "-E$build" "-N0$build" "$PSScriptRoot/Delphi/SalesDelphi.dpr"
        } else {
            & fpc -Twin64 -Px86_64 -B "-Fu$sdk/delphi" "-FU$build" "-FE$build" "$PSScriptRoot/Delphi/SalesDelphi.dpr"
        }
        if ($LASTEXITCODE) { throw '请检查 Delphi Win64 或 Free Pascal 工具链。' }
        $exe = "$build/SalesDelphi.exe"
        & "$PSScriptRoot/Add-Manifest.ps1" -Executable $exe
    }
    'CSharp' {
        $project = "$PSScriptRoot/CSharp/Demo.NativeCSharp.csproj"
        $version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.NativeSdkVersion.InnerText
        if (!$NativeSdkFeed) {
            $NativeSdkFeed = "$build/feed"
            & dotnet pack "$repo/sdk/csharp/ArtsReport.NativeSdk.csproj" -c Release "-p:Version=$version" --artifacts-path "$build/sdk" -o $NativeSdkFeed -v:q
            if ($LASTEXITCODE) { throw 'C# SDK 打包失败。' }
        }
        & dotnet publish $project -c Release -r win-x64 --source $NativeSdkFeed --source $PackageSource --packages "$build/packages" --artifacts-path "$build/app" -o "$build/bin" -v:q
        if ($LASTEXITCODE) { throw 'C# 示例发布失败。' }
        $exe = "$build/bin/Demo.NativeCSharp.exe"
    }
}
$originalRuntime = $env:ARTSREPORT_RUNTIME_DIR
$originalSdk = $env:ARTSREPORT_SDK_DIR
Push-Location -LiteralPath $out
try {
    $env:ARTSREPORT_RUNTIME_DIR = $runtime
    $env:ARTSREPORT_SDK_DIR = $sdk
    Write-Host "示例目录 $out"
    foreach ($item in $Action) {
        & $exe @prefix $item.ToLowerInvariant()
        if ($LASTEXITCODE) { throw "$Language $item 失败，退出码 $LASTEXITCODE" }
    }
} finally {
    $env:ARTSREPORT_RUNTIME_DIR = $originalRuntime
    $env:ARTSREPORT_SDK_DIR = $originalSdk
    Pop-Location
}
