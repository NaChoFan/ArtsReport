# 从本仓最新源码构建两个隔离的桌面示例。只检查产物，不启动程序或提交作业。
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw '构建并验证 WinForms 示例需要 Windows。' }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
$work = Join-Path $root ".artifacts/queue-demos/$([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'))"
$source = (New-Item -ItemType Directory -Path "$work/src").FullName
Copy-Item -LiteralPath "$root/demo/Directory.Build.props" -Destination $source

# 两个桌面项目都会通过 desktop-designer-assets.targets 发布 WASM。顺序构建，复用本轮设计器和编译缓存。
$common = @('-c', $Configuration, '--nologo', '--artifacts-path', "$work/build",
    "-p:ArtsReportDesignerRoot=$work/designer/", "-p:ArtsReportDesignerBuild=$work/designer-build/")

foreach ($name in 'WinForms', 'Avalonia') {
    $demo = Join-Path $root "demo/$name"
    $stage = Join-Path $source $name
    $output = Join-Path $work $name
    $hostProject = "ArtsReport.$name"
    $projectFile = "Demo.$name.csproj"

    # 不复制 bin、obj 或用户配置。原始 Demo 仍可独立使用已发布的包。
    foreach ($folder in '.', 'Views', 'Data') {
        $destination = [IO.Directory]::CreateDirectory((Join-Path $stage $folder)).FullName
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $demo $folder) -File) {
            $path = Join-Path $destination $file.Name
            if ($file.Extension -in '.cs', '.resx', '.axaml', '.manifest' -or $file.Name -like '*.artsreport.json') {
                Copy-Item -LiteralPath $file.FullName -Destination $path
            }
        }
    }

    # 仅替换报表宿主引用，保留原项目的命名空间、设计器资源关系和 Avalonia 主题。
    $project = [xml](Get-Content -Raw -Encoding UTF8 -LiteralPath "$demo/$projectFile")
    $package = $project.SelectSingleNode("/Project/ItemGroup/PackageReference[@Include='ArtsReport.$name']")
    if (!$package) { throw "$projectFile 缺少 ArtsReport.$name 引用。" }
    $reference = $project.CreateElement('ProjectReference')
    $reference.SetAttribute('Include', "$root/src/$hostProject/$hostProject.csproj")
    [void]$package.ParentNode.ReplaceChild($reference, $package)
    $project.Save("$stage/$projectFile")

    & dotnet build "$stage/$projectFile" @common --output $output
    if ($LASTEXITCODE -ne 0) { throw "$name 示例构建失败。" }

    foreach ($file in "Demo.$name.exe", "$hostProject.dll", 'ArtsReport.Printing.Platform.dll',
        'ArtsReport.Integration.dll', 'hello.artsreport.json', 'blank.artsreport.json', 'designer/index.html', 'designer/_framework/blazor.boot.json') {
        if (!(Test-Path -LiteralPath "$output/$file" -PathType Leaf)) { throw "$name 缺少 $file。" }
    }
    if ((Get-FileHash -LiteralPath "$work/designer/wwwroot/index.html").Hash -ne (Get-FileHash -LiteralPath "$output/designer/index.html").Hash) {
        throw "$name 未使用本轮发布的设计器。"
    }
    Write-Host "已验证 $output/Demo.$name.exe"
}
