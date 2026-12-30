param(
    [ValidateSet("win-x64", "linux-x64", "osx-x64", "osx-arm64", "linux-arm64")]
    [string]$RuntimeIdentifier = "win-x64",

    [string]$Configuration = "Release",

    # 验收可使用独立目录，避免覆盖已经交付或归档的动态库。
    [string]$OutputDirectory = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$project = Join-Path $repoRoot "src\ArtsReport.Printing.Native\ArtsReport.Printing.Native.csproj"
$output = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    Join-Path $repoRoot "artifacts\native\$RuntimeIdentifier"
} else {
    [System.IO.Path]::GetFullPath($OutputDirectory)
}

$isWindowsRid = $RuntimeIdentifier.StartsWith("win-")
$isLinuxRid = $RuntimeIdentifier.StartsWith("linux-")
$isMacRid = $RuntimeIdentifier.StartsWith("osx-")
$currentIsWindows = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Windows)
$currentIsLinux = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Linux)
$currentIsMac = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::OSX)

if (($isWindowsRid -and -not $currentIsWindows) -or ($isLinuxRid -and -not $currentIsLinux) -or ($isMacRid -and -not $currentIsMac)) {
    throw "Native AOT does not support cross-OS compilation. Run this script on the target OS or the matching CI runner for $RuntimeIdentifier."
}

# Native 项目自身声明 PublishAot 和 NativeLib，避免向托管依赖传递原生编译选项。
dotnet publish $project `
    -c $Configuration `
    -r $RuntimeIdentifier `
    -o $output `
    --self-contained true

# PowerShell不会自动把原生命令的非零退出码当作异常；必须先判断，不能用旧DLL存在冒充本次发布成功。
if ($LASTEXITCODE -ne 0) {
    throw "Native AOT publish failed with exit code $LASTEXITCODE. Existing artifacts are not evidence of a successful build."
}

$libraryName = if ($isWindowsRid) {
    "ArtsReportPrint.dll"
}
elseif ($isLinuxRid) {
    "libArtsReportPrint.so"
}
elseif ($isMacRid) {
    "libArtsReportPrint.dylib"
}
else {
    throw "Unsupported runtime identifier: $RuntimeIdentifier"
}

$libraryPath = Join-Path $output $libraryName
if (-not (Test-Path $libraryPath)) {
    throw "Native library publish failed. Artifact not found: $libraryPath"
}

Write-Host "Native library published: $libraryPath"
