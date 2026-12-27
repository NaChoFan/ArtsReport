param(
    [string]$ArtifactsPath = "artifacts",
    [string]$OutputPath = "artifacts/release-manifest.sha256",
    [string]$Version = "0.1.0",
    [string]$PackageDirectory,
    [string]$NativeSourceDirectory,
    [string]$ExpectedSourceFingerprint,
    [switch]$Verify
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
if ($PackageDirectory) {
    if ($PSVersionTable.PSVersion.Major -lt 7) { throw '交付包清单模式需要PowerShell 7。' }
    Import-Module (Join-Path $PSScriptRoot 'ReleasePackage.psm1') -Force
    if ($Verify) { Test-ReleasePackageManifest -Directory $PackageDirectory }
    else { New-ReleasePackageManifest -Directory $PackageDirectory -SourceDirectory $repoRoot -NativeSourceDirectory $NativeSourceDirectory -ExpectedSourceFingerprint $ExpectedSourceFingerprint }
    return
}
if ($Verify -or $NativeSourceDirectory -or $ExpectedSourceFingerprint) { throw '交付核验选项需要同时指定PackageDirectory。' }
$artifactRoot = Resolve-Path (Join-Path $repoRoot $ArtifactsPath)
$manifestPath = Join-Path $repoRoot $OutputPath
$manifestDirectory = Split-Path -Parent $manifestPath

New-Item -ItemType Directory -Force $manifestDirectory | Out-Null

$files = Get-ChildItem -Path $artifactRoot -Recurse -File |
    Where-Object {
        $_.FullName -notlike "*.pdb" -and
        $_.FullName -notlike "*.xml" -and
        $_.FullName -notlike "*release-manifest.sha256" -and
        (
            $_.Extension -notin @(".zip", ".nupkg") -or
            $_.Name -like "*.$Version.*" -or
            $_.Name -like "*.$Version.zip" -or
            $_.Name -like "*.$Version.nupkg"
        )
    } |
    Sort-Object FullName

$lines = foreach ($file in $files) {
    $hash = Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName
    $relative = [System.IO.Path]::GetRelativePath($repoRoot, $file.FullName).Replace("\", "/")
    "$($hash.Hash.ToLowerInvariant())  $relative"
}

$lines | Set-Content -Encoding UTF8 -Path $manifestPath
Write-Host "Release manifest written: $manifestPath"
