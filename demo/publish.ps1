param([string]$OutputDirectory, [string]$NativeDirectory, [switch]$SkipCpp)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -lt 7) { throw '发布交付包需要PowerShell 7。' }
if (!$SkipCpp -and [string]::IsNullOrWhiteSpace($NativeDirectory)) { throw '发布C++演示必须指定已验证的NativeDirectory；仅发布托管演示请显式使用SkipCpp。' }
if (!$SkipCpp) {
    $NativeDirectory = (Resolve-Path -LiteralPath $NativeDirectory).ProviderPath
    foreach ($name in @('ArtsReportPrint.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $NativeDirectory $name) -PathType Leaf)) { throw "缺少Native依赖：$name" }
    }
}
Import-Module (Join-Path $PSScriptRoot '../scripts/ReleasePackage.psm1') -Force
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $PSScriptRoot ("../.artifacts/demos/" + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-win-x64')
}
$releasePath = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $releasePath) { throw '交付目录已存在，请使用新的目录，不覆盖历史包或混入旧文件。' }
if ($releasePath.StartsWith($repository + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    & git -C $repository check-ignore -q $releasePath
    if ($LASTEXITCODE -ne 0) { throw '仓库内交付目录必须位于Git忽略区，避免包文件污染源码指纹。' }
}
$sourceBefore = Get-ReleaseSourceIdentity $repository
New-Item -ItemType Directory -Path $releasePath | Out-Null
# 产品依赖和设计器静态资源均来自项目声明的 NuGet 包，保持与开发者直接运行时一致。
foreach ($demoName in @('WinForms', 'SqlParameters', 'Wpf', 'Avalonia', 'Web')) {
    $projectPath = Join-Path $PSScriptRoot "$demoName/Demo.$demoName.csproj"
    # Roslyn 需要完整程序集及动态代码，发布时保留依赖，不裁剪、不使用 AOT。
    & dotnet publish $projectPath -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath $demoName) -m:1 --nologo
    if ($LASTEXITCODE -ne 0) { throw "$demoName 发布失败，退出码：$LASTEXITCODE" }
    if (!(Test-Path -LiteralPath (Join-Path $releasePath "$demoName/designer/_framework/blazor.boot.json"))) { throw "$demoName 设计器部署不完整。" }
    $launcher = "@echo off`r`nstart `"ArtsReport $demoName`" /D `"%~dp0$demoName`" `"%~dp0$demoName\Demo.$demoName.exe`"`r`n"
    if ($demoName -eq 'Web') { $launcher += "start `"`" `"http://127.0.0.1:5188`"`r`n" }
    Set-Content -LiteralPath (Join-Path $releasePath "Start-$demoName.cmd") -Value $launcher -Encoding ascii
}
# 同包提供自包含的无UI接入入口，接收方不必先安装SDK或打开桌面窗口。
& dotnet publish (Join-Path $PSScriptRoot '../samples/integration/HostIntegrationSmoke.csproj') -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath 'IntegrationCheck') -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw '无UI接入入口发布失败。' }
# 单独提供三种模板格式的验证程序。
& dotnet publish (Join-Path $PSScriptRoot '../samples/Examples/Demo.Smoke.csproj') -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath 'HostCheck') -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw '报表格式验证入口发布失败。' }
@('# ArtsReport 示例', '',
  '运行 Start-*.cmd 打开对应演示。要查看、复制或编译示例，请阅读 [Demo 入门](demo/README.md)。',
  '文件校验步骤见 [交付说明](DELIVERY.md)。') |
    Set-Content -LiteralPath (Join-Path $releasePath 'README.md') -Encoding utf8
if (!$SkipCpp) {
& (Join-Path $PSScriptRoot 'Cpp/build.ps1') -OutputDirectory (Join-Path $releasePath 'Cpp') -NativeDirectory $NativeDirectory
& dotnet publish (Join-Path $PSScriptRoot '../src/ArtsReport.DesktopHost/ArtsReport.DesktopHost.csproj') -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath 'Cpp/DesktopHost') -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw 'C++ 所用正式产品窗口发布失败。' }
Set-Content -LiteralPath (Join-Path $releasePath 'Start-Cpp.cmd') -Value "@echo off`r`nstart `"ArtsReport C++`" /D `"%~dp0Cpp`" `"%~dp0Cpp\Demo.Cpp.exe`"" -Encoding ascii
}
# 交付源码与发布指纹使用相同的 Git 索引范围，排除未跟踪的本地文件。
$inputs = Get-ReleaseTrackedPath -Directory $repository -PathSpec @('sdk', 'docs', 'samples/integration', 'samples/Examples', 'samples/Warehouse', 'samples/DllReference', 'demo/templates', 'demo/QuickStart', 'demo/WinForms', 'demo/SqlParameters', 'demo/Wpf', 'demo/Avalonia', 'demo/Web', 'demo/Cpp', 'demo/Native', 'demo/NuGet.Config', 'demo/Directory.Build.props', 'demo/Directory.Build.targets', 'demo/ArtsReport.Demos.slnx', 'demo/README.md', 'demo/run.ps1', 'demo/build.ps1')
foreach ($relative in $inputs) {
    $source = Join-Path $repository $relative
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    if (((Get-Item -LiteralPath $source -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'SDK/文档不允许链接文件。' }
    $destination = Join-Path $releasePath $relative
    New-Item -ItemType Directory -Path (Split-Path $destination) -Force | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination
}
$manifestScript = Join-Path $PSScriptRoot '../scripts/write-release-manifest.ps1'
$toolsDirectory = Join-Path $releasePath 'tools'
# SDK项目依赖仓库级目标框架/编译属性；交付这些属性，不能靠发布机的父目录配置让SDK假通过。
Copy-Item -LiteralPath (Join-Path $repository 'Directory.Build.props') -Destination (Join-Path $releasePath 'Directory.Build.props')
New-Item -ItemType Directory -Path $toolsDirectory | Out-Null
foreach ($toolName in @('write-release-manifest.ps1','ReleasePackage.psm1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../scripts/$toolName") -Destination (Join-Path $toolsDirectory $toolName)
}
@('# 交付包核验说明', '',
    '通过Start-*.cmd启动对应示例；README包含开发说明，对接契约见docs/integration-guide.md。',
    'PowerShell 7离线核验命令：./tools/write-release-manifest.ps1 -PackageDirectory . -Verify',
    '清单只证明文件集合/长度/哈希及所记录来源匹配，不是数字签名或安全、UI、真机打印认证。',
    ('本包包含C++ Native演示：' + (!$SkipCpp)),
    '不要在交付目录存入日志或用户模板；额外文件会使完整文件集核验失败。') |
    Set-Content -LiteralPath (Join-Path $releasePath 'DELIVERY.md') -Encoding utf8
& $manifestScript -PackageDirectory $releasePath -NativeSourceDirectory $(if ($SkipCpp) { '' } else { $NativeDirectory }) -ExpectedSourceFingerprint $sourceBefore.fingerprint
& $manifestScript -PackageDirectory $releasePath -Verify
Write-Output "Demo交付包已发布并完成文件级核验：$releasePath；不代表真实UI或纸张验收。"
