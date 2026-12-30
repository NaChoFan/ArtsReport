param(
    [ValidateSet('WinForms', 'SqlParameters', 'Wpf', 'Avalonia', 'Web', 'QuickStart', 'Warehouse', 'Cpp', 'Rust', 'C', 'CSharp', 'Python', 'Node', 'Java', 'Go', 'Delphi')]
    [string]$Demo = 'QuickStart',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$NativeDirectory,
    [string]$VerifyDirectory,
    [ValidateSet('pdf','html','preview','design','script','print')][string]$Action = 'pdf'
)
$ErrorActionPreference = 'Stop'
if ($VerifyDirectory -and $Demo -ne 'Warehouse') { throw '仅 Warehouse 支持 -VerifyDirectory。' }
if ($Demo -in 'C','CSharp','Python','Node','Java','Go','Delphi') {
    if (!$NativeDirectory) { throw '请用 -NativeDirectory 指定包含 ArtsReport.Runtime.dll 的 AOT 或 JIT 目录。' }
    & "$PSScriptRoot/Native/run-sample.ps1" -Language $Demo -RuntimeDirectory $NativeDirectory -Action $Action
    return
}
if ($PSBoundParameters.ContainsKey('Action')) { throw '仅多语言 C ABI 控制台示例支持 -Action。' }
if ($Demo -in 'Cpp', 'Rust') {
    if (!$NativeDirectory) { throw '请用 -NativeDirectory 指定原生库发布目录。' }
    & "$PSScriptRoot/Native/run.ps1" -Language $Demo -Configuration $Configuration -NativeDirectory $NativeDirectory
    return
}
# 仓储示例已移至 samples，保留原有的启动和离线验收命令。
$project = if ($Demo -eq 'Warehouse') { '../samples/Warehouse/Demo.Warehouse.csproj' } else { "$Demo/Demo.$Demo.csproj" }
$arguments = @()
if ($VerifyDirectory) { $arguments = @('--', '--verify', [IO.Path]::GetFullPath($VerifyDirectory, $PWD.Path)) }
& dotnet run --project (Join-Path $PSScriptRoot $project) -c $Configuration @arguments
if ($LASTEXITCODE -ne 0) { throw "$Demo 运行失败，退出码为 $LASTEXITCODE" }
