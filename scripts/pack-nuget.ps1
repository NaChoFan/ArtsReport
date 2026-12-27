param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$Version,
    [string]$OutputDirectory,
    [string]$DesignerAssetsDirectory,
    [string]$BuildDirectory,
    [ValidateNotNullOrEmpty()][ValidatePattern('^[a-z0-9]+(-[a-z0-9]+)+$')]
    [string[]]$ScriptHostRuntimeIdentifiers = @('win-x64')
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
# 本地包使用独立预发布号，避免 NuGet 对相同 ID 和版本复用旧程序集或静态资源。
if (!$Version) {
    $baseVersion = ([xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
    $Version = "$baseVersion-local.$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))"
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') { throw '请指定三段式版本号，可带预发布后缀。' }

$local = !$OutputDirectory
$localRoot = Join-Path $root 'demo/packages'
if ($local) { $OutputDirectory = Join-Path $localRoot $Version }
$feed = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
# 默认保留增量编译缓存。并行任务可指定各自的中间目录，避免调试符号被另一进程占用。
$build = if ($BuildDirectory) { [IO.Path]::GetFullPath($BuildDirectory, $root) } else { Join-Path $root '.artifacts/nuget-build' }
if (!$DesignerAssetsDirectory) {
    $designer = Join-Path $build 'designer'
    & (Join-Path $root 'demo/prepare-designer.ps1') -OutputDirectory $designer
    $DesignerAssetsDirectory = Join-Path $designer 'wwwroot'
}
$assets = (Resolve-Path -LiteralPath $DesignerAssetsDirectory).ProviderPath
$pack = @('-c', $Configuration, '--artifacts-path', (Join-Path $build 'managed'),
    "-p:Version=$Version", "-p:PackageOutputPath=$feed", '-m:1', '--nologo', '-v:minimal')

# 宿主依赖 Integration。先单独发布，随后只打包本轮输出，避免循环引用或混入上次构建的其他架构。
$hostProject = Join-Path $root 'src/ArtsReport.ScriptHost/ArtsReport.ScriptHost.csproj'
$hostRoot = Join-Path $build "script-host/publish/$([Guid]::NewGuid().ToString('N'))"
foreach ($rid in ($ScriptHostRuntimeIdentifiers | Select-Object -Unique)) {
    $destination = Join-Path $hostRoot $rid
    $publish = @('publish', $hostProject, '-c', $Configuration, '-r', $rid, '-o', $destination,
        '--artifacts-path', (Join-Path $build 'script-host/build'), '--self-contained', 'true',
        "-p:Version=$Version", '-p:RuntimeFrameworkVersion=8.0.34', '-p:UseAppHost=true',
        '-p:PublishAot=false', '-p:PublishTrimmed=false', '-p:PublishSingleFile=false',
        '-p:PublishDocumentationFiles=false', '-p:CopyOutputSymbolsToPublishDirectory=false',
        '-m:1', '--nologo', '-v:minimal')
    & dotnet @publish
    if ($LASTEXITCODE -ne 0) { throw "ScriptHost 发布失败，目标平台 $rid。" }
    $executable = if ($rid.StartsWith('win-')) { 'ArtsReport.ScriptHost.exe' } else { 'ArtsReport.ScriptHost' }
    foreach ($name in $executable, 'System.Private.CoreLib.dll', 'Microsoft.CodeAnalysis.CSharp.Scripting.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $destination $name))) { throw "ScriptHost 发布缺少 $rid/$name。" }
    }
}

# 先打包唯一的 WASM 资源，再由三个 UI 包按同版本声明传递依赖。
$assetProject = Join-Path $root 'src/ArtsReport.Designer.Assets/ArtsReport.Designer.Assets.csproj'
& dotnet pack $assetProject @pack "-p:ArtsReportDesignerWwwRoot=$assets"
if ($LASTEXITCODE -ne 0) { throw '设计器资源包生成失败。' }

$solution = Join-Path $PSScriptRoot 'ArtsReport.Packages.slnx'
& dotnet pack $solution @pack '-p:ArtsReportUseDesignerPackage=true' "-p:RestoreAdditionalProjectSources=$feed" "-p:ArtsReportScriptHostRoot=$hostRoot"
if ($LASTEXITCODE -ne 0) { throw '报表 NuGet 包生成失败。' }

# 所有包生成成功后才切换 Demo 版本，防止失败的构建覆盖上次可用配置。
$projects = @($assetProject) + ([xml](Get-Content -Raw $solution)).Solution.Project.Path
foreach ($project in $projects) {
    $id = [IO.Path]::GetFileNameWithoutExtension($project)
    $package = Join-Path $feed "$id.$Version.nupkg"
    if (!(Test-Path -LiteralPath $package)) { throw "缺少包 $id.$Version" }

    # 项目引用可能由 MSBuild 自动编译，却没被加入打包清单。按实际发布依赖检查，避免切换到不完整的本地源。
    $archive = [System.IO.Compression.ZipFile]::OpenRead($package)
    try {
        $reader = [System.IO.StreamReader]::new($archive.GetEntry("$id.nuspec").Open())
        try { $manifest = [xml]$reader.ReadToEnd() }
        finally { $reader.Dispose() }
        foreach ($dependency in $manifest.SelectNodes("//*[local-name()='dependency']")) {
            $name = $dependency.GetAttribute('id')
            if ($name -like 'ArtsReport.*' -and !(Test-Path -LiteralPath (Join-Path $feed "$name.$Version.nupkg"))) {
                throw "$id 依赖 $name，但包源缺少同版本包。请检查 ArtsReport.Packages.slnx。"
            }
        }
    }
    finally { $archive.Dispose() }
}
if ($local) {
    $props = "<Project><PropertyGroup><ArtsReportPackageVersion>$Version</ArtsReportPackageVersion></PropertyGroup></Project>"
    Set-Content -LiteralPath (Join-Path $localRoot 'Current.props') -Value $props -Encoding utf8
}
Write-Host "已生成 $($projects.Count) 个 NuGet 包，版本 $Version，目录 $feed"
