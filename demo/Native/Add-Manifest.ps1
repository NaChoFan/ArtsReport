# 给原生示例嵌入 Windows 兼容性清单。应在编译后、签名前执行，保留已有的 UAC、DPI 和其他资源。
[CmdletBinding()]
param([Parameter(Mandatory, Position=0)][string]$Executable)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($env:OS -ne 'Windows_NT') { throw '嵌入清单需要 Windows SDK 的 mt.exe。' }
$target = Get-Item -LiteralPath $Executable
if ($target.Extension -ine '.exe' -or $target.PSIsContainer) { throw '请指定已编译的示例 EXE 文件。' }
if ((Get-AuthenticodeSignature -LiteralPath $target.FullName).Status -ne 'NotSigned') {
    throw '请在签名前嵌入清单，不能改写已签名的应用。'
}
$mt = (Get-Command mt.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (!$mt) {
    $kits = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue).KitsRoot10
    if (!$kits) { $kits = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits/10' }
    $mt = Get-ChildItem -Path "$kits/bin/*/x64/mt.exe" -File -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$mt) { throw '找不到 mt.exe。请安装 Windows SDK，或在 Visual Studio 开发者终端中运行。' }

# 只补齐缺失的 supportedOS。已有清单的程序继续使用原来的程序集标识和运行权限。
$source = (Resolve-Path -LiteralPath "$PSScriptRoot/Rust/app.manifest").ProviderPath
[xml]$defaults = Get-Content -LiteralPath $source -Raw -Encoding utf8
$required = $defaults.assembly.compatibility.application.supportedOS
$resource = "$($target.FullName);#1"
$temp = [IO.Path]::GetTempFileName()
try {
    $diagnostic = & $mt -nologo "-inputresource:$resource" "-out:$temp" 2>&1
    if ($LASTEXITCODE -eq 0) {
        [xml]$existing = Get-Content -LiteralPath $temp -Raw -Encoding utf8
        $parent = $existing.assembly.compatibility
        if (!$parent) {
            [void]$existing.DocumentElement.AppendChild($existing.ImportNode($defaults.assembly.compatibility, $true))
        } elseif (!$parent.application) {
            [void]$parent.AppendChild($existing.ImportNode($defaults.assembly.compatibility.application, $true))
        } else {
            foreach ($entry in $required) {
                if ($parent.application.supportedOS.Id -notcontains $entry.Id) {
                    [void]$parent.application.AppendChild($existing.ImportNode($entry, $true))
                }
            }
        }
        $existing.Save($temp)
        $source = $temp
    } elseif ("$diagnostic" -notmatch 'c101008c') {
        throw "无法读取原清单。$diagnostic"
    }

    & $mt -nologo -manifest $source "-outputresource:$resource"
    if ($LASTEXITCODE -ne 0) { throw "嵌入清单失败，mt.exe 退出码 $LASTEXITCODE。" }
    & $mt -nologo "-inputresource:$resource" "-out:$temp"
    if ($LASTEXITCODE -ne 0) { throw '不能从 EXE 回读清单。' }
    [xml]$verified = Get-Content -LiteralPath $temp -Raw -Encoding utf8
    foreach ($entry in $required) {
        if ($verified.assembly.compatibility.application.supportedOS.Id -notcontains $entry.Id) {
            throw "清单缺少 supportedOS $($entry.Id)。"
        }
    }
    Write-Output "已核对 $($required.Count) 项 Windows 兼容性声明 $($target.FullName)"
} finally {
    Remove-Item -LiteralPath $temp -Force
}
