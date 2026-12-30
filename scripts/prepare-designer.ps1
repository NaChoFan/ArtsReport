param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../.artifacts/desktop-ui/designer-assets'),
    [string]$PublicVersion
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/..").Path
$projectPath = Join-Path $repo 'src/ArtsReport.Designer.WebAssembly/ArtsReport.Designer.WebAssembly.csproj'
$build = "$repo/.artifacts/desktop-ui/designer-build"
$options = @()
if ($PublicVersion) {
    if ($PublicVersion -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw '公开设计器需要明确的版本号。' }
    if (Test-Path $OutputDirectory) { throw '请指定新的公共设计器发布目录。' }
    $build = "$repo/.artifacts/desktop-ui/public-$([guid]::NewGuid().ToString('N'))"
    # WebCIL 也会嵌入第三方程序集的调试目录，须在 IL 链接阶段一并移除。
    $options = @("-p:Version=$PublicVersion", "-p:PathMap=$repo=/_/ArtsReport",
        '-p:DebugType=none', '-p:DebugSymbols=false', '-p:TrimmerRemoveSymbols=true',
        '-p:EnableSourceControlManagerQueries=false', '-p:IncludeSourceRevisionInInformationalVersion=false',
        '-p:EnableSourceLink=false', '-p:PublishRepositoryUrl=false', '-p:RepositoryCommit=',
        '-p:RepositoryType=', '-p:SourceRevisionId=', '-p:PackageProjectUrl=', '-p:RepositoryUrl=')
}
# 单独发布 WASM，避免 Windows RID 和自包含属性传入浏览器工程。
& dotnet publish $projectPath -c Release -o $OutputDirectory --artifacts-path $build -m:1 --nologo @options
if ($LASTEXITCODE -ne 0) { throw "设计器发布失败，退出码：$LASTEXITCODE" }
