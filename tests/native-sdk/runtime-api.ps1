# Windows x64，在独立进程中验证发布目录的 C ABI。不会打开窗口或调用打印。
# pwsh -File tests/native-sdk/runtime-api.ps1 -RuntimeDirectory artifacts/native-demo/JIT -Mode JIT -Scripts With
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RuntimeDirectory,
    [Parameter(Mandatory)][ValidateSet('AOT', 'JIT')][string]$Mode,
    [ValidateSet('With', 'Without', 'Auto')][string]$Scripts = 'Auto',
    [string]$SdkDirectory = "$PSScriptRoot/../../sdk"
)
$ErrorActionPreference = 'Stop'
$runtime = (Resolve-Path -LiteralPath $RuntimeDirectory).ProviderPath
$dll = (Resolve-Path -LiteralPath (Join-Path $runtime 'ArtsReport.Runtime.dll')).ProviderPath
$include = (Resolve-Path -LiteralPath (Join-Path $SdkDirectory 'c/include')).ProviderPath
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$output = Join-Path $root ".artifacts/native-tests/$Mode-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $output | Out-Null
Write-Host "ABI 产物目录 $output"

# Native AOT 以调用方 EXE 为应用目录。保留原发布目录和调用方现有文件。
if ($Mode -eq 'AOT') {
    foreach ($item in 'ScriptHost', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll') {
        $source = Join-Path $runtime $item
        if (Test-Path -LiteralPath $source) {
            Copy-Item -LiteralPath $source -Destination (Join-Path $output $item) -Recurse
        }
    }
}
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw '需要安装 MSVC x64 C++ 编译器。' }
# 一个 PowerShell 会话常连续检查四套部署，避免反复扩展 MSVC 的 PATH。
if ($env:VSCMD_ARG_TGT_ARCH -ne 'x64' -or !(Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    & "$installation/Common7/Tools/Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
}
Push-Location -LiteralPath $output
try {
    & cl.exe /nologo /std:c++20 /EHsc /utf-8 /MT /W3 /DUNICODE /D_UNICODE /DNOMINMAX "/I$include" "$PSScriptRoot/runtime-api.cpp" /Fe:runtime-api.exe
    if ($LASTEXITCODE -ne 0) { throw '编译 C ABI 验收程序失败。' }

    $template = @{
        parameters = @(@{ name = 'Caption'; defaultValue = 'unset' })
        dataSources = @(@{ name = 'Items'; kind = 'Object'; enabled = $true
            fields = @(@{ name = 'Name'; dataType = 'String' }) })
        pages = @(@{ bands = @(
            @{ name = 'Header'; kind = 'ReportTitle'; height = 15
                components = @([ordered]@{ '$type' = 'text'; name = 'Title'; width = 150; height = 10; expression = '[Parameters.Caption]' }) },
            @{ name = 'Body'; kind = 'Data'; dataSourceName = 'Items'; height = 13
                components = @([ordered]@{ '$type' = 'text'; name = 'Item'; width = 150; height = 10; expression = '[Fields.Name]' }) }
        ) })
    }
    $template | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath '基础模板.artsreport.json' -Encoding utf8
    $template['startReportEvent'] = 'Started'
    $template['scriptCode'] = 'void Started(object sender, EventArgs args) { Report.SetParameterValue("Caption", "Script" + (6 * 7)); } ' +
        'string Label() => (string)Report.GetParameterValue("Caption") + "-" + Report.GetColumnValue("Items.Name");'
    $template.pages[0].bands[1].components[0].expression = 'Label()'
    $template | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath '脚本模板.artsreport.json' -Encoding utf8
    & "$output/runtime-api.exe" $dll $output $Mode $Scripts
    if ($LASTEXITCODE -ne 0) { throw "C ABI 验收失败，退出码 $LASTEXITCODE。" }
} finally {
    Pop-Location
}
