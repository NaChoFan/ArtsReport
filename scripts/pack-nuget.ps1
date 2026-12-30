param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$Version,
    [string]$OutputDirectory,
    [string]$DesignerAssetsDirectory,
    [string]$BuildDirectory,
    [switch]$PublicRelease,
    [ValidateNotNullOrEmpty()][ValidatePattern('^[a-z0-9]+(-[a-z0-9]+)+$')]
    [string[]]$ScriptHostRuntimeIdentifiers = @('win-x64')
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
# 本地包使用独立预发布号，避免 NuGet 对相同 ID 和版本复用旧程序集或静态资源。
if (!$Version) {
    $baseVersion = ([xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))).SelectSingleNode('/Project/PropertyGroup[not(@Condition)]/Version').InnerText
    $Version = "$baseVersion-local.$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))"
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') { throw '请指定三段式版本号，可带预发布后缀。' }

# 公开包使用明确版本和独立输出，避免携带工作区路径、私有仓库信息或本地调试文件。
$releaseOptions = @()
if ($PublicRelease) {
    if (!$PSBoundParameters.ContainsKey('Version') -or !$OutputDirectory -or !$DesignerAssetsDirectory -or $Configuration -ne 'Release') {
        throw '公开打包须使用 Release 并指定版本、独立输出目录和已移除调试文件的设计器资源目录。'
    }
    $releaseOptions = @(
        "-p:PathMap=$root=/_/ArtsReport", '-p:DebugType=none', '-p:DebugSymbols=false',
        '-p:EnableSourceControlManagerQueries=false', '-p:IncludeSourceRevisionInInformationalVersion=false',
        '-p:EnableSourceLink=false', '-p:PublishRepositoryUrl=false', '-p:RepositoryCommit=',
        '-p:RepositoryType=', '-p:SourceRevisionId=', '-p:PackageProjectUrl=', '-p:RepositoryUrl='
    )
}

$local = !$OutputDirectory
$localRoot = Join-Path $root 'demo/packages'
if ($local) { $OutputDirectory = Join-Path $localRoot $Version }
$feed = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
# 默认保留增量编译缓存。并行任务可指定各自的中间目录，避免调试符号被另一进程占用。
$build = if ($BuildDirectory) { [IO.Path]::GetFullPath($BuildDirectory, $root) } else { Join-Path $root '.artifacts/nuget-build' }
if (!$DesignerAssetsDirectory) {
    $designer = Join-Path $build 'designer'
    & (Join-Path $root 'scripts/prepare-designer.ps1') -OutputDirectory $designer
    $assets = Join-Path $designer 'wwwroot'
} else {
    # 只给打包暂存目录添加第三方声明，不改动调用方提供的静态资源。
    $source = (Resolve-Path -LiteralPath $DesignerAssetsDirectory).ProviderPath
    $assets = Join-Path $build "designer-package/$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Force -Path $assets | Out-Null
    Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $assets -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices/Designer.txt') -Destination (Join-Path $assets 'ARTSREPORT-THIRD-PARTY-NOTICES.txt') -Force
$pack = @('-c', $Configuration, '--artifacts-path', (Join-Path $build 'managed'),
    "-p:Version=$Version", "-p:PackageOutputPath=$feed", '-m:1', '--nologo', '-v:minimal')

$pack += $releaseOptions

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
    & dotnet @publish @releaseOptions
    if ($LASTEXITCODE -ne 0) { throw "ScriptHost 发布失败，目标平台 $rid。" }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices/Host.txt') -Destination (Join-Path $destination 'ARTSREPORT-THIRD-PARTY-NOTICES.txt')
    $executable = if ($rid.StartsWith('win-')) { 'ArtsReport.ScriptHost.exe' } else { 'ArtsReport.ScriptHost' }
    foreach ($name in $executable, 'System.Private.CoreLib.dll', 'Microsoft.CodeAnalysis.CSharp.Scripting.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $destination $name))) { throw "ScriptHost 发布缺少 $rid/$name。" }
    }
}

# 先打包唯一的 WASM 资源，再由桌面和 Web 宿主包按同版本声明传递依赖。
$assetProject = Join-Path $root 'src/ArtsReport.Designer.Assets/ArtsReport.Designer.Assets.csproj'
& dotnet pack $assetProject @pack "-p:ArtsReportDesignerWwwRoot=$assets"
if ($LASTEXITCODE -ne 0) { throw '设计器资源包生成失败。' }

# UI 包还原刚生成的同版 Designer.Assets。公开候选使用本轮专属缓存，避免覆盖使用者的签名包。
if ($PublicRelease) {
    $cache = Join-Path $build "candidate-cache/$([Guid]::NewGuid().ToString('N'))"
    $pack += "-p:RestorePackagesPath=$cache"
}
$solution = Join-Path $PSScriptRoot 'ArtsReport.Packages.slnx'
& dotnet pack $solution @pack '-p:ArtsReportUseDesignerPackage=true' "-p:RestoreAdditionalProjectSources=$feed" "-p:ArtsReportScriptHostRoot=$hostRoot"
if ($LASTEXITCODE -ne 0) { throw '报表 NuGet 包生成失败。' }

# 发布前检查所有包及其依赖。独立示例始终使用各自项目声明的公开包版本。
$projects = @($assetProject) + ([xml](Get-Content -Raw $solution)).Solution.Project.Path
foreach ($project in $projects) {
    $id = [IO.Path]::GetFileNameWithoutExtension($project)
    $package = Join-Path $feed "$id.$Version.nupkg"
    if (!(Test-Path -LiteralPath $package)) { throw "缺少包 $id.$Version" }

    # 项目引用可能由 MSBuild 自动编译，却没被加入打包清单。按实际发布依赖检查，避免交付不完整的本地源。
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
# 为使用本地包源的集成工程保留版本标记。
if ($local) {
    $props = "<Project><PropertyGroup><ArtsReportPackageVersion>$Version</ArtsReportPackageVersion></PropertyGroup></Project>"
    Set-Content -LiteralPath (Join-Path $localRoot 'Current.props') -Value $props -Encoding utf8
}
Write-Host "已生成 $($projects.Count) 个 NuGet 包，版本 $Version，目录 $feed"
