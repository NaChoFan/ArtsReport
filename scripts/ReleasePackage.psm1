Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ReleaseFiles {
    <# .SYNOPSIS 只枚举普通目录/文件，拒绝链接与重解析点，不跟随包外资源。 #>
    param([string]$Directory)
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($Directory))
    $files = [Collections.Generic.List[IO.FileInfo]]::new()
    while ($pending.Count -gt 0) {
        $current = $pending.Pop()
        if (($current.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw '交付目录不允许重解析点。' }
        foreach ($item in $current.EnumerateFileSystemInfos()) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw '交付文件不允许符号链接或重解析点。' }
            if ($item -is [IO.DirectoryInfo]) { $pending.Push($item) }
            elseif ($item -is [IO.FileInfo]) { $files.Add($item) }
        }
    }
    return $files.ToArray() | Sort-Object FullName
}

function Get-ReleaseTrackedPath {
    <# .SYNOPSIS 按 Git 索引枚举相对路径，源码指纹和发布构建使用同一范围。 #>
    param([string]$Directory, [string[]]$PathSpec = @('.'))
    $tracked = & git -C $Directory ls-files -z --cached -- @PathSpec
    if ($LASTEXITCODE -ne 0) { throw '无法枚举 Git 跟踪的源码文件。' }
    return ($tracked -join "`n").Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
}

function Get-ReleaseSourceIdentity {
    <# .SYNOPSIS 记录 Git 提交和受跟踪文件的工作区内容，包含这些文件尚未提交的修改。 #>
    param([string]$Directory)
    $source = (Resolve-Path -LiteralPath $Directory).ProviderPath
    $commit = & git -C $source rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw '无法读取交付源码Git提交。' }
    $status = @(& git -C $source status --porcelain --untracked-files=no)
    if ($LASTEXITCODE -ne 0) { throw '无法读取交付源码状态。' }
    [string[]]$paths = @(Get-ReleaseTrackedPath -Directory $source)
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    $digest = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($relative in $paths) {
            $path = Join-Path $source $relative
            $item = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
            $value = if ($null -eq $item) { 'MISSING' }
                elseif (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { 'LINK:' + ($item.Target -join ',') }
                elseif ($item -is [IO.FileInfo]) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
                else { 'DIRECTORY' }
            $digest.AppendData([Text.Encoding]::UTF8.GetBytes($relative + [char]0 + $value + [char]0))
        }
        return [ordered]@{ gitCommit = "$commit".Trim(); gitDirty = $status.Count -gt 0;
            fingerprint = [Convert]::ToHexString($digest.GetHashAndReset()).ToLowerInvariant(); fileCount = $paths.Count }
    }
    finally { $digest.Dispose() }
}

function Get-ReleaseSnapshot {
    <# .SYNOPSIS 完整文件清单包含XML/PDB/资源，不沿用旧归档清单的版本后缀筛选。 #>
    param([string]$Directory)
    $root = (Resolve-Path -LiteralPath $Directory).ProviderPath
    $manifest = Join-Path $root 'delivery-manifest.json'
    $entries = foreach ($file in (Get-ReleaseFiles $root)) {
        if ($file.FullName -eq $manifest) { continue }
        [ordered]@{ path = [IO.Path]::GetRelativePath($root, $file.FullName).Replace('\','/');
            length = $file.Length; sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    }
    return @($entries)
}

function New-ReleasePackageManifest {
    <# .SYNOPSIS 为新交付目录写完整性和来源清单，已存在清单不重新封装掩盖篡改。 #>
    param([string]$Directory, [string]$SourceDirectory, [string]$NativeSourceDirectory, [string]$ExpectedSourceFingerprint)
    $root = (Resolve-Path -LiteralPath $Directory).ProviderPath
    if ($root -eq [IO.Path]::GetPathRoot($root) -or $root -eq (Resolve-Path -LiteralPath $SourceDirectory).ProviderPath) { throw '不能将卷根或源码根作为交付目录。' }
    $manifest = Join-Path $root 'delivery-manifest.json'
    if (Test-Path -LiteralPath $manifest) { throw '交付清单已存在，请使用Verify核验，或发布到新的空目录。' }
    $source = Get-ReleaseSourceIdentity $SourceDirectory
    if ($ExpectedSourceFingerprint -and $ExpectedSourceFingerprint -ne $source.fingerprint) { throw '发布期间源码快照发生变化，请重新发布到新目录。' }
    $files = @(Get-ReleaseSnapshot $root)
    if ($files.Count -eq 0) { throw '交付目录没有文件，不能生成成功清单。' }
    $native = $null
    if (Test-Path -LiteralPath (Join-Path $root 'Cpp/ArtsReportPrint.dll')) {
        if ([string]::IsNullOrWhiteSpace($NativeSourceDirectory)) { throw '包含C++ Native库时必须明确指定NativeSourceDirectory，禁止暗选旧DLL。' }
        $nativeRoot = (Resolve-Path -LiteralPath $NativeSourceDirectory).ProviderPath
        $nativeFiles = foreach ($name in @('ArtsReportPrint.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll')) {
            $origin = Join-Path $nativeRoot $name
            $entry = @($files | Where-Object { $_.path -eq "Cpp/$name" })
            if (!(Test-Path -LiteralPath $origin -PathType Leaf) -or $entry.Count -ne 1) { throw "缺少Native依赖：$name" }
            $hash = (Get-FileHash -LiteralPath $origin -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($hash -ne $entry[0].sha256) { throw "包内Native依赖与指定来源不一致：$name" }
            [ordered]@{ path = "Cpp/$name"; sha256 = $hash }
        }
        $native = [ordered]@{ sourceLabel = 'win-x64';
            assurance = 'file-hash-match-only'; files = @($nativeFiles) }
    }
    elseif ($NativeSourceDirectory) { throw '提供了Native来源，但包中没有Cpp/ArtsReportPrint.dll。' }
    $data = [ordered]@{ schemaVersion = 1; createdUtc = [DateTime]::UtcNow.ToString('O');
        sourceAtManifestTime = $source; native = $native; files = $files }
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($data | ConvertTo-Json -Depth 12))
    $stream = [IO.File]::Open($manifest, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    return $manifest
}

function Test-ReleasePackageManifest {
    <# .SYNOPSIS 离线核验完整文件集合、长度与SHA-256，路径不能越出包根；不执行包内程序。 #>
    param([string]$Directory)
    $root = (Resolve-Path -LiteralPath $Directory).ProviderPath
    $actual = @(Get-ReleaseSnapshot $root)
    $document = Get-Content -LiteralPath (Join-Path $root 'delivery-manifest.json') -Raw | ConvertFrom-Json
    if (($document.schemaVersion -isnot [int] -and $document.schemaVersion -isnot [long]) -or $document.schemaVersion -ne 1) { throw '不支持的交付清单版本。' }
    if (@($document.files).Count -eq 0) { throw '交付文件清单不能为空。' }
    $expected = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $document.files) {
        $path = $entry.path
        if ($path -isnot [string] -or [string]::IsNullOrWhiteSpace($path) -or $path.Contains('\') -or $path.Contains(':') -or
            $path.StartsWith('/') -or (@($path.Split('/') | Where-Object { $_ -in @('','.', '..') }).Count -gt 0) -or
            $path -eq 'delivery-manifest.json' -or $entry.sha256 -notmatch '^[0-9a-fA-F]{64}$' -or
            ($entry.length -isnot [int] -and $entry.length -isnot [long]) -or $entry.length -lt 0) {
            throw '交付清单包含非法路径、长度或哈希。'
        }
        if (!$expected.TryAdd($path, $entry)) { throw '交付清单存在重复或大小写冲突路径。' }
    }
    if ($actual.Count -ne $expected.Count) { throw '包内文件集合变化：有文件缺失或额外混入。' }
    foreach ($file in $actual) {
        if (!$expected.ContainsKey($file.path)) { throw "包中混入未知文件：$($file.path)" }
        $entry = $expected[$file.path]
        if ($entry.length -ne $file.length -or $entry.sha256 -ne $file.sha256) { throw "交付文件校验失败：$($file.path)" }
    }
    if ($expected.ContainsKey('Cpp/ArtsReportPrint.dll') -ne ($null -ne $document.native)) { throw 'Native来源记录与包内容不匹配。' }
    if ($null -ne $document.native) {
        if ($document.native.assurance -ne 'file-hash-match-only' -or @($document.native.files).Count -ne 3) { throw 'Native来源记录不完整或声明了未验证的保证。' }
        $nativeNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($nativeFile in $document.native.files) {
            if ($nativeFile.path -notin @('Cpp/ArtsReportPrint.dll','Cpp/libSkiaSharp.dll','Cpp/libHarfBuzzSharp.dll') -or
                !$nativeNames.Add($nativeFile.path) -or !$expected.ContainsKey($nativeFile.path) -or
                $expected[$nativeFile.path].sha256 -ne $nativeFile.sha256) { throw 'Native来源记录与包内哈希不一致。' }
        }
    }
    return [pscustomobject]@{ Verified = $true; Files = $actual.Count; ManifestSha256 = (Get-FileHash -LiteralPath (Join-Path $root 'delivery-manifest.json') -Algorithm SHA256).Hash }
}

Export-ModuleMember -Function Get-ReleaseTrackedPath, Get-ReleaseSourceIdentity, Get-ReleaseSnapshot, New-ReleasePackageManifest, Test-ReleasePackageManifest
