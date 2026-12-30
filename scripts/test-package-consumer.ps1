param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][string]$Version,
    [string]$RuntimeIdentifier = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath
$feed = (Resolve-Path -LiteralPath $PackageDirectory).ProviderPath
$project = Join-Path $repo 'tests/PackageConsumer/PackageConsumer.csproj'
$work = Join-Path $repo ".artifacts/package-consumer/$([Guid]::NewGuid().ToString('N'))"

foreach ($mode in 'jit', 'aot') {
    # 分开还原和发布，保证同一台机器上的普通版和原生版不会复用对方的中间文件。
    $build = Join-Path $work $mode
    $output = Join-Path $build 'published'
    $options = @('publish', $project, '-c', 'Release', '-r', $RuntimeIdentifier, '-o', $output,
        '--artifacts-path', $build, '-p:ImportDirectoryBuildProps=false', '-p:ImportDirectoryBuildTargets=false',
        "-p:RestoreAdditionalProjectSources=$feed", "-p:ArtsReportPackageVersion=$Version",
        "-p:PublishAot=$($mode -eq 'aot')", '-warnaserror', '-v:minimal')
    $messages = & dotnet @options 2>&1
    $code = $LASTEXITCODE
    $messages | ForEach-Object { Write-Host $_ }
    if ($code -ne 0 -or ($messages -match '\bIL[23]\d{3}\b|will always throw because')) {
        throw "$mode 发布失败或出现裁剪、单文件、AOT 诊断。"
    }

    # 从还原结果核对每个内部包的版本和实际字节，防止旧的同版本全局缓存造成误判。
    $assetsPath = Join-Path $build 'obj/PackageConsumer/project.assets.json'
    $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json -AsHashtable
    # 单包接入不应还原业务数据库驱动。另查发布文件，覆盖通过打包目标嵌入的 ScriptHost。
    $driver = '^(ArtsReport\.Data\.Providers|Microsoft\.Data\.SqlClient|System\.Data\.SqlClient|Microsoft\.Data\.Sqlite|MySqlConnector|Npgsql|Oracle\.ManagedDataAccess|SQLitePCLRaw|e_sqlite3)(\.|/|$)'
    $unexpected = @($assets.libraries.Keys | Where-Object { $_ -match $driver })
    $unexpected += @(Get-ChildItem -LiteralPath $output -File -Recurse |
        Where-Object { $_.Name -match $driver } | Select-Object -ExpandProperty Name)
    if ($unexpected.Count) { throw "$mode 单包应用意外包含数据库驱动或方言包：$($unexpected -join ', ')" }
    $packages = @($assets.libraries.Keys | Where-Object { $_ -like 'ArtsReport.*' })
    if ($packages -notcontains "ArtsReport.Integration/$Version") { throw '缺少指定版本的 Integration 包。' }
    foreach ($package in $packages) {
        $id, $resolved = $package.Split('/')
        $path = Join-Path $feed "$id.$Version.nupkg"
        $hash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($path)))
        if ($resolved -ne $Version -or $hash -cne $assets.libraries[$package].sha512) {
            throw "$package 与待发布包不一致，请检查版本或同名缓存。"
        }
    }

    $file = if ($RuntimeIdentifier.StartsWith('win-')) { 'PackageConsumer.exe' } else { 'PackageConsumer' }
    $hostDirectory = Join-Path $output 'ScriptHost'
    if ($mode -eq 'aot') {
        $hostName = if ($RuntimeIdentifier.StartsWith('win-')) { 'ArtsReport.ScriptHost.exe' } else { 'ArtsReport.ScriptHost' }
        foreach ($name in $hostName, 'System.Private.CoreLib.dll', 'Microsoft.CodeAnalysis.CSharp.Scripting.dll') {
            if (!(Test-Path -LiteralPath (Join-Path $hostDirectory $name))) { throw "原生发布目录缺少 ScriptHost/$name。" }
        }
        # 对照包中整个 RID 子目录，避免只复制入口而漏掉运行时、本地化资源或延迟加载的 DLL。
        $prefix = "tools/ScriptHost/$RuntimeIdentifier/"
        $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "ArtsReport.Integration.$Version.nupkg"))
        try {
            $files = @($archive.Entries | Where-Object { $_.FullName.StartsWith($prefix, [StringComparison]::Ordinal) -and $_.Name })
            if (!$files.Count -or $files.Count -ne @(Get-ChildItem -LiteralPath $hostDirectory -File -Recurse -Force).Count) {
                throw 'ScriptHost 目录与包中的文件数量不符。'
            }
            foreach ($entry in $files) {
                $filePath = Join-Path $hostDirectory $entry.FullName.Substring($prefix.Length)
                $stream = $entry.Open()
                try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
                finally { $stream.Dispose() }
                if ((Get-FileHash -LiteralPath $filePath).Hash -cne $hash) { throw "ScriptHost 文件与包不符，$($entry.Name)" }
            }
            Write-Host "已逐一核对 ScriptHost 的 $($files.Count) 个发布文件。"
        }
        finally { $archive.Dispose() }
        # 只临时改名本次独立验收目录里的宿主。先测缺失诊断，不受后续运行中的文件占用影响。
        $inactive = Join-Path $output 'ScriptHost.disabled'
        Rename-Item -LiteralPath $hostDirectory -NewName 'ScriptHost.disabled'
        try {
            & (Join-Path $output $file) $mode --missing-host
            if ($LASTEXITCODE -ne 0) { throw "缺失 ScriptHost 的静态报表验收失败，退出码 $LASTEXITCODE。" }
        }
        finally { Rename-Item -LiteralPath $inactive -NewName 'ScriptHost' }
    }
    elseif (Test-Path -LiteralPath $hostDirectory) {
        throw '普通 .NET 发布不应复制 ScriptHost。'
    }
    Write-Host "$mode 已核对 $($packages.Count) 个内部包，执行 $output/$file"
    & (Join-Path $output $file) $mode
    if ($LASTEXITCODE -ne 0) { throw "$mode 集成程序运行失败，退出码 $LASTEXITCODE。" }
}
