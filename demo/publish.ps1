param([string]$OutputDirectory, [string]$DesignerAssetsDirectory, [string]$NativeDirectory, [switch]$SkipCpp)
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
if ([string]::IsNullOrWhiteSpace($DesignerAssetsDirectory)) {
    $designerOutput = Join-Path $releasePath 'designer-assets'
    & (Join-Path $PSScriptRoot 'prepare-designer.ps1') -OutputDirectory $designerOutput
    $DesignerAssetsDirectory = Join-Path $designerOutput 'wwwroot'
}
if (!(Test-Path (Join-Path $DesignerAssetsDirectory '_framework/blazor.boot.json'))) { throw 'Designer assets are incomplete.' }
# 预编译资源也必须是普通文件树，不能在递归复制时跟随包外链接。
Get-ReleaseSnapshot -Directory $DesignerAssetsDirectory | Out-Null
# 所有托管宿主只从同一版本的 NuGet 包发布。交付目录附上这些包，便于独立编译随包示例。
& (Join-Path $PSScriptRoot '../scripts/pack-nuget.ps1') -DesignerAssetsDirectory $DesignerAssetsDirectory
$current = Join-Path $PSScriptRoot 'packages/Current.props'
$version = ([xml](Get-Content -Raw $current)).Project.PropertyGroup.ArtsReportPackageVersion
$packages = New-Item -ItemType Directory -Path (Join-Path $releasePath 'demo/packages')
Copy-Item -LiteralPath $current -Destination $packages.FullName
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "packages/$version") -Destination $packages.FullName -Recurse
foreach ($demoName in @('WinForms', 'Wpf', 'Avalonia', 'Web')) {
    $projectPath = Join-Path $PSScriptRoot "$demoName/Demo.$demoName.csproj"
    # Roslyn 需要完整程序集及动态代码，发布时保留依赖，不裁剪、不使用 AOT。
    & dotnet publish $projectPath "-p:ArtsReportPackageVersion=$version" -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath $demoName) -m:1 --nologo
    if ($LASTEXITCODE -ne 0) { throw "$demoName 发布失败，退出码：$LASTEXITCODE" }
    if (!(Test-Path -LiteralPath (Join-Path $releasePath "$demoName/designer/_framework/blazor.boot.json"))) { throw "$demoName 设计器部署不完整。" }
    $launcher = "@echo off`r`nstart `"ArtsReport $demoName`" /D `"%~dp0$demoName`" `"%~dp0$demoName\Demo.$demoName.exe`"`r`n"
    if ($demoName -eq 'Web') { $launcher += "start `"`" `"http://127.0.0.1:5188`"`r`n" }
    Set-Content -LiteralPath (Join-Path $releasePath "Start-$demoName.cmd") -Value $launcher -Encoding ascii
}
# 同包提供自包含的无UI接入入口，接收方不必先安装SDK或打开桌面窗口。
& dotnet publish (Join-Path $PSScriptRoot '../samples/integration/HostIntegrationSmoke.csproj') -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath 'IntegrationCheck') -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw '无UI接入入口发布失败。' }
# 提供可直接运行的命令行示例。
& dotnet publish (Join-Path $PSScriptRoot 'Smoke/Demo.Smoke.csproj') "-p:ArtsReportPackageVersion=$version" -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath 'HostCheck') -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw '命令行示例发布失败。' }
if (!$SkipCpp) {
& (Join-Path $PSScriptRoot 'Cpp/build.ps1') -OutputDirectory (Join-Path $releasePath 'Cpp') -NativeDirectory $NativeDirectory
& dotnet publish (Join-Path $PSScriptRoot '../src/ArtsReport.DesktopHost/ArtsReport.DesktopHost.csproj') -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o (Join-Path $releasePath 'Cpp/DesktopHost') -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw 'C++ 所用正式产品窗口发布失败。' }
Set-Content -LiteralPath (Join-Path $releasePath 'Start-Cpp.cmd') -Value "@echo off`r`nstart `"ArtsReport C++`" /D `"%~dp0Cpp`" `"%~dp0Cpp\Demo.Cpp.exe`"" -Encoding ascii
}
# 只附带 Git 跟踪的示例源码、SDK 与运行所需的样例资源。
$examples = @('Directory.Build.props', 'LICENSE', 'demo/README.md', 'demo/Examples/README.md',
    'sdk/README.md', 'demo/build.ps1', 'demo/run.ps1', 'demo/Cpp/build.ps1',
    'samples/integration/orders.json', 'samples/integration/Program.cs', 'samples/integration/verify.ps1',
    'samples/data/invoice-items.json', 'samples/templates/invoice.artsreport.json')
$paths = Get-ReleaseTrackedPath -Directory $repository -PathSpec ($examples + @("demo", "sdk"))
foreach ($relative in $paths) {
    if ($relative -notin $examples -and
        $relative -notmatch '^(demo|sdk)/.+\.(cs|csproj|slnx|props|targets|xaml|axaml|resx|cpp|hpp|c|h|rc|frx|xml|html|js|css|py|toml)$' -and
        $relative -notmatch '^(demo/(WinForms/templates|templates|QuickStart)/[^/]+\.artsreport\.json|sdk/node/package\.json)$') { continue }
    $source = Join-Path $repository $relative
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    if ((Get-Item -LiteralPath $source -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "不支持链接文件 $relative" }
    $destination = Join-Path $releasePath $relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    [IO.File]::Copy($source, $destination)
}
$toolsDirectory = New-Item -ItemType Directory -Path (Join-Path $releasePath 'tools')
foreach ($toolName in @('write-release-manifest.ps1','ReleasePackage.psm1')) {
    Copy-Item -LiteralPath (Join-Path $repository "scripts/$toolName") -Destination $toolsDirectory.FullName
}
@('# ArtsReport 示例包', '',
    '运行根目录的 `Start-*.cmd` 启动对应示例。开发说明见 [示例指南](demo/README.md) 和 [原生 SDK](sdk/README.md)。',
    '在包根目录用 PowerShell 7 执行 `./tools/write-release-manifest.ps1 -PackageDirectory . -Verify`，核对文件清单、长度和 SHA-256。',
    '请在首次运行前核验。新增或改动文件都会导致核验失败。') |
    Set-Content -LiteralPath (Join-Path $releasePath 'README.md') -Encoding utf8
$manifestScript = Join-Path $PSScriptRoot '../scripts/write-release-manifest.ps1'
& $manifestScript -PackageDirectory $releasePath -NativeSourceDirectory $(if ($SkipCpp) { '' } else { $NativeDirectory }) -ExpectedSourceFingerprint $sourceBefore.fingerprint
& $manifestScript -PackageDirectory $releasePath -Verify
Write-Output "示例包已发布并通过文件核验 $releasePath"
