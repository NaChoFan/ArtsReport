param(
    [string]$Configuration = "Release",
    [string]$Version = "0.1.0",
    [switch]$SkipNative
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$artifacts = Join-Path $repoRoot "artifacts"
$nugetOutput = Join-Path $artifacts "nuget"
$packagesOutput = Join-Path $artifacts "packages"

New-Item -ItemType Directory -Force $nugetOutput | Out-Null
New-Item -ItemType Directory -Force $packagesOutput | Out-Null

function Invoke-DotNet {
    param([string[]]$Arguments)

    $output = & dotnet @Arguments 2>&1
    $output | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -eq 0) {
        return
    }

    dotnet build-server shutdown | Out-Null
    Start-Sleep -Seconds 2

    $output = & dotnet @Arguments 2>&1
    $output | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet command failed after retry: dotnet $($Arguments -join ' ')"
    }
}

function Compress-Directory {
    param(
        [string]$SourceDirectory,
        [string]$DestinationPath
    )

    if (-not (Test-Path $SourceDirectory)) {
        throw "Directory not found: $SourceDirectory"
    }

    # 独立 SDK 自带许可，其他发行包从仓库根目录补入许可文件。
    $entries = @(Join-Path $SourceDirectory "*")
    if (-not (Test-Path -LiteralPath (Join-Path $SourceDirectory "LICENSE") -PathType Leaf)) {
        $entries += Join-Path $repoRoot "LICENSE"
    }
    Compress-Archive -Path $entries -DestinationPath $DestinationPath -Force
}

& (Join-Path $PSScriptRoot 'pack-nuget.ps1') -Configuration $Configuration -Version $Version -OutputDirectory $nugetOutput
if (-not $SkipNative) {
    & (Join-Path $PSScriptRoot 'test-package-consumer.ps1') -PackageDirectory $nugetOutput -Version $Version -RuntimeIdentifier win-x64
}

$publishTargets = @(
    @{ Name = "Desktop"; Project = "src/ArtsReport.Desktop/ArtsReport.Desktop.csproj"; Output = "desktop" }
)

foreach ($target in $publishTargets) {
    $output = Join-Path $artifacts $target.Output
    Invoke-DotNet -Arguments @("publish", (Join-Path $repoRoot $target.Project), "-c", $Configuration, "-o", $output, "-p:BuildInParallel=false", "-v:minimal")
    Compress-Directory $output (Join-Path $packagesOutput "ArtsReport.$($target.Name).$Version.zip")
}

if (-not $SkipNative) {
    & (Join-Path $PSScriptRoot "publish-native.ps1") -RuntimeIdentifier "win-x64" -Configuration $Configuration
    if ($LASTEXITCODE -ne 0) {
        throw "Native publish failed."
    }

    Compress-Directory (Join-Path $artifacts "native/win-x64") (Join-Path $packagesOutput "ArtsReport.Native.win-x64.$Version.zip")
}

Compress-Directory (Join-Path $repoRoot "sdk/c") (Join-Path $packagesOutput "ArtsReport.Sdk.C.$Version.zip")
Compress-Directory (Join-Path $repoRoot "sdk/python") (Join-Path $packagesOutput "ArtsReport.Sdk.Python.$Version.zip")
Compress-Directory (Join-Path $repoRoot "sdk/node") (Join-Path $packagesOutput "ArtsReport.Sdk.Node.$Version.zip")

Write-Host "Release packages created under $packagesOutput"
Write-Host "NuGet packages created under $nugetOutput"
