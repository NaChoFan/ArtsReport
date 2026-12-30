# 为经典易语言等 32 位 Windows 应用生成进程内 stdcall 运行时。
# 使用 Release 发布好的 WASM 资源，输出目录必须是新路径，避免混入旧 DLL。
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DesignerRoot,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$EnableScripts
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw '请使用 Windows 上的 PowerShell 7。' }
$repo = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
$assets = (Resolve-Path -LiteralPath $DesignerRoot).Path
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $target) { throw "请指定不存在的输出目录，已有文件不会被替换。$target" }
foreach ($file in 'index.html','_framework/blazor.boot.json','host-bridge.js') {
    if (!(Test-Path -LiteralPath "$assets/wwwroot/$file" -PathType Leaf)) {
        throw "DesignerRoot 须指向设计器发布目录，缺少 wwwroot/$file。"
    }
}

# 隔离两种脚本配置和中间产物。Avalonia 的发布目标复制 wwwroot 到 designer。
$work = Join-Path $repo ".artifacts/runtime-x86/$([guid]::NewGuid().ToString('N'))"
$publish = Join-Path $work 'runtime'
Push-Location -LiteralPath $repo
try {
    & dotnet publish "$repo/src/ArtsReport.Runtime/ArtsReport.Runtime.csproj" -c Release -r win-x86 `
        --self-contained false --artifacts-path "$work/build" -o $publish -m:1 --nologo -v:minimal `
        -p:ArtsReportRuntimeAot=false -p:ArtsReportRuntimeDesktop=true `
        "-p:ArtsReportEnableScripts=$($EnableScripts.IsPresent)" "-p:ArtsReportPreparedDesignerRoot=$assets" `
        -p:DebugType=none -p:DebugSymbols=false -p:PublishDocumentationFiles=false `
        -p:CopyOutputSymbolsToPublishDirectory=false -p:EnableSourceControlManagerQueries=false `
        "-p:PathMap=$repo=/_/ArtsReport"
    if ($LASTEXITCODE) { throw 'win-x86 JIT 运行时发布失败。' }

    # 子进程只负责构建桥接库，避免把 MSVC 工具链环境带回调用方。
    & "$PSHOME/pwsh.exe" -NoProfile -NonInteractive -File "$PSScriptRoot/build-hostfxr-bridge.ps1" `
        -Architecture x86 -OutputDirectory $publish
    if ($LASTEXITCODE) { throw 'x86 hostfxr 桥接库编译失败。' }
} finally { Pop-Location }

foreach ($file in 'ArtsReport.Runtime.dll','ArtsReport.Runtime.Managed.dll',
    'ArtsReport.Runtime.Managed.runtimeconfig.json','ArtsReport.Runtime.Managed.deps.json',
    'libSkiaSharp.dll','libHarfBuzzSharp.dll','designer/index.html',
    'designer/_framework/blazor.boot.json','designer/host-bridge.js') {
    if (!(Test-Path -LiteralPath "$publish/$file" -PathType Leaf)) { throw "缺少发布文件 $file。" }
}
if ($EnableScripts) {
    if (!(Test-Path -LiteralPath "$publish/Microsoft.CodeAnalysis.CSharp.Scripting.dll")) {
        throw '脚本版本缺少 Roslyn 脚本组件。'
    }
} elseif (Get-ChildItem -LiteralPath $publish -Filter 'Microsoft.CodeAnalysis*.dll' -Recurse -File) {
    throw '无脚本版本混入了 Roslyn 组件。'
}

foreach ($file in 'hello.artsreport.json','items.json') {
    Copy-Item -LiteralPath "$repo/demo/Native/$file" -Destination $publish
}
New-Item -ItemType Directory -Path "$publish/notices" -Force | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/notices/Host.txt","$PSScriptRoot/notices/Designer.txt" -Destination "$publish/notices"
New-Item -ItemType Directory -Path $target | Out-Null
# Skia 与 HarfBuzz 的原生符号不受托管发布开关控制，发布包只保留运行文件。
Get-ChildItem -LiteralPath $publish -Force |
    Where-Object { $_.PSIsContainer -or $_.Extension -ne '.pdb' } |
    Copy-Item -Destination $target -Recurse
Write-Host "已生成 Windows x86 JIT 运行时，脚本启用状态为 $($EnableScripts.IsPresent)。"
Write-Host "目标机器需要安装 .NET 8 x86 运行时。输出目录为 $target"
