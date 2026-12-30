# Windows x64 真实窗口验收。只给本次子进程拥有的预览和设计窗口发送 WM_CLOSE，不触发任何打印入口。
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidateSet('Cpp','Rust')][string]$Language,
    [Parameter(Mandatory)][ValidateSet('AOT','JIT')][string]$Mode,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [ValidateRange(20,600)][int]$TimeoutSeconds = 180
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw '请使用 Windows x64 PowerShell 7。' }
$root = (Resolve-Path -LiteralPath $Directory).ProviderPath
$exe, $mainTitle = if ($Language -eq 'Cpp') { 'Demo.Cpp.exe', 'ArtsReport · C++ 报表' } else { 'artsreport-rust.exe', 'ArtsReport · Rust' }
$program = (Resolve-Path -LiteralPath (Join-Path $root $exe)).ProviderPath
$receipt = Join-Path $root 'runtime-check.txt'
$evidence = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EvidenceDirectory)).FullName
$prefix = Join-Path $evidence "$Language-$Mode"
Add-Type -AssemblyName System.Drawing.Common
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (!('ArtsReportWindowCheck' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class ArtsReportWindowCheck
{
    private delegate bool Visitor(IntPtr hwnd, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect area);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(long point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, int flags);
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    public static int ProcessId(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out int pid); return pid; }
    public static IntPtr Find(int pid, string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || ProcessId(hwnd) != pid) return true;
            var name = new StringBuilder(256);
            GetWindowTextW(hwnd, name, name.Capacity);
            if (name.ToString() != title) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }
    public static Rect Bounds(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var area)) throw new InvalidOperationException("无法读取报表窗口范围。");
        return area;
    }
    // 只在验证目标处于前台且采样点均属于它时抓取可见客户区，避免截取别的应用或桌面。
    public static bool OwnsArea(IntPtr hwnd, int x, int y, int width, int height)
    {
        if (GetForegroundWindow() != hwnd) return false;
        for (int i=0; i<=12; i++)
        for (int j=0; j<=10; j++)
        {
            int px=x+i*(width-1)/12, py=y+j*(height-1)/10;
            var hit=WindowFromPoint(((long)py << 32) | (uint)px);
            if (GetAncestor(hit, 2) != hwnd) return false;
        }
        return true;
    }
    public static bool CloseDialog(int pid, IntPtr parent, IntPtr hwnd)
    {
        return ProcessId(parent)==pid && ProcessId(hwnd)==pid && GetWindow(hwnd, 4)==parent &&
            !IsWindowEnabled(parent) && PostMessageW(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }
}
'@
}

function Get-ReportWindowText([IntPtr]$Handle) {
    # Avalonia 状态栏来自实际首屏解码和 WebView 的 open / enableSaving 回执。
    try {
        $element = [System.Windows.Automation.AutomationElement]::FromHandle($Handle)
        $filter = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
        $labels = $element.FindAll([System.Windows.Automation.TreeScope]::Descendants, $filter)
        return (($labels | ForEach-Object { $_.Current.Name }) -join ' ')
    } catch { return '' }
}

function Save-ReportWindow([IntPtr]$Handle, [string]$Path, [bool]$Design, [bool]$Ready) {
    $area = [ArtsReportWindowCheck]::Bounds($Handle)
    # 略去系统不可见的调整大小边框。WebView 是合成子窗口，优先采集真实合成后的屏幕像素。
    $left = $area.Left + 14
    $top = $area.Top + 15
    $width = $area.Right - $left - 14
    $height = $area.Bottom - $top - 15
    if ($width -lt 400 -or $height -lt 240) { return }
    $visible = [ArtsReportWindowCheck]::OwnsArea($Handle, $left, $top, $width, $height)
    $bitmap = [Drawing.Bitmap]::new($width, $height)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        try {
            if ($visible) {
                $graphics.CopyFromScreen($left, $top, 0, 0, $bitmap.Size)
                if (![ArtsReportWindowCheck]::OwnsArea($Handle, $left, $top, $width, $height)) { return }
            } else {
                $dc = $graphics.GetHdc()
                try { if (![ArtsReportWindowCheck]::PrintWindow($Handle, $dc, 2)) { return } }
                finally { $graphics.ReleaseHdc($dc) }
            }
        } finally { $graphics.Dispose() }
        # 验证画布有明暗细节及销售清单特有的浅绿表头，不接受空白 WebView 或只有工具栏的截图。
        $ink = $paper = $heading = 0
        $step = [Math]::Max(3, [int]($width / 210))
        for ($y = [int]($height * 0.18); $y -lt $height * 0.88; $y += $step) {
            for ($x = [int]($width * 0.16); $x -lt $width * 0.84; $x += $step) {
                $pixel = $bitmap.GetPixel($x,$y)
                if ($pixel.R -lt 130 -and $pixel.G -lt 145 -and $pixel.B -lt 155) { $ink++ }
                if ($pixel.R -gt 249 -and $pixel.G -gt 249 -and $pixel.B -gt 249) { $paper++ }
                if ([Math]::Abs([int]$pixel.R-229) -le 3 -and [Math]::Abs([int]$pixel.G-243) -le 3 -and [Math]::Abs([int]$pixel.B-240) -le 3) { $heading++ }
            }
        }
        if ($ink -lt 15 -or $paper -lt 180 -or (!$Design -and $heading -lt 60)) { return }
        if (!$Ready -and $heading -lt 75) { return }
        $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
        return [ordered]@{ capture = $(if ($visible) {'screen'} else {'window'}); textReady=$Ready; ink=$ink; paper=$paper; salesHeader=$heading }
    } finally { $bitmap.Dispose() }
}

function Wait-ReportWindow([string]$Title, [string]$Stage, [IntPtr]$Owner) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $status = ''
    $visibleSince = $null
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        if ($app.HasExited) { throw "等待 $Stage 时示例提前退出，退出码 $($app.ExitCode)。" }
        $handle = [ArtsReportWindowCheck]::Find($app.Id, $Title)
        if ($handle -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 150; continue }
        if ($Stage -eq 'main') { return $handle }
        $actualOwner = [ArtsReportWindowCheck]::GetWindow($handle, 4)
        # Avalonia 在 Show 内部应用临时所有者，调用返回后原生窗口重新绑定。主窗必须从一开始就禁用。
        if ($null -eq $visibleSince) { $visibleSince = $timer.ElapsedMilliseconds }
        if ([ArtsReportWindowCheck]::IsWindowEnabled($Owner)) { throw "$Stage 显示时主窗仍启用。" }
        if ($actualOwner -ne $Owner -and $timer.ElapsedMilliseconds - $visibleSince -lt 1500) {
            Start-Sleep -Milliseconds 50
            continue
        }
        if ($actualOwner -ne $Owner) {
            throw "$Stage 模态关系错误。期望所有者 $Owner，实际 $actualOwner，窗口 $handle。"
        }
        $design = $Stage -eq 'design'
        $status = Get-ReportWindowText $handle
        $ready = if ($design) { $status -match '保存将写入模板文件|新模板保存到程序目录' } else { $status -match '已显示整单|第\s*1\s*/\s*[1-9]\d*\s*页' }
        if ($ready -or [string]::IsNullOrWhiteSpace($status) -or $timer.Elapsed.TotalSeconds -ge 8) {
            Start-Sleep -Milliseconds 450
            $image = Save-ReportWindow $handle "$prefix-$Stage.png" $design $ready
            if ($image) {
                if ($app.HasExited -or ![ArtsReportWindowCheck]::CloseDialog($app.Id, $Owner, $handle)) {
                    throw "窗口归属改变或 $Stage 关闭消息投递失败。"
                }
                return [ordered]@{ title=$Title; pid=$app.Id; hwnd=$handle.ToInt64(); owner=$actualOwner.ToInt64(); ownerEnabled=$false; image=$image }
            }
        }
        Start-Sleep -Milliseconds 500
    }
    throw "等待 $Stage 窗口或销售模板内容超时。$($status.Substring(0,[Math]::Min(240,$status.Length)))"
}

$start = [Diagnostics.ProcessStartInfo]::new($program)
$start.WorkingDirectory = $root
$start.UseShellExecute = $false
$start.ArgumentList.Add('--verify-runtime')
$previousDpi = [ArtsReportWindowCheck]::SetThreadDpiAwarenessContext(-4)
$app = $null
try {
    $app = [Diagnostics.Process]::Start($start)
    $owner = Wait-ReportWindow $mainTitle 'main' 0
    $preview = Wait-ReportWindow 'ArtsReport · 报表预览' 'preview' $owner
    $designer = Wait-ReportWindow 'ArtsReport · 报表设计器' 'design' $owner
    if (!$app.WaitForExit(30000)) { throw '关闭设计窗口后宿主没有按时退出。' }
    $lines = @(Get-Content -LiteralPath $receipt -Encoding utf8)
    if ($app.ExitCode -ne 0 -or $lines.Count -ne 8 -or $lines[2] -cnotmatch '^scriptPid=([1-9]\d*)$') {
        throw '示例进程退出或脚本进程号回执异常。'
    }
    $scriptProcess = [int]$Matches[1]
    $expected = @("appPid=$($app.Id)", "mode=$($Mode.ToUpperInvariant())", "scriptPid=$scriptProcess",
        'preview=started', 'preview=completed', 'design=started', 'design=completed', 'PASS')
    if (($lines -join "|") -cne ($expected -join "|") -or (($scriptProcess -eq $app.Id) -ne ($Mode -eq 'JIT'))) {
        throw '示例回执、窗口恢复或脚本进程与运行时不符。'
    }
    $result = [ordered]@{ language=$Language; mode=$Mode; appPid=$app.Id; scriptPid=$scriptProcess;
        preview=$preview; design=$designer; receipt=$lines; exitCode=$app.ExitCode }
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$prefix-windows.json" -Encoding utf8
    Write-Output "$Language $Mode PASS appPid=$($app.Id) scriptPid=$scriptProcess $prefix-windows.json"
} finally {
    if ($previousDpi -ne [IntPtr]::Zero) { [void][ArtsReportWindowCheck]::SetThreadDpiAwarenessContext($previousDpi) }
    if ($null -ne $app) {
        # 只对本脚本创建的进程实例兜底清理，绝不按程序名批量终止。
        if (!$app.HasExited) { $app.Kill(); [void]$app.WaitForExit(5000) }
        if (Test-Path -LiteralPath $receipt -PathType Leaf) {
            $text = [IO.File]::ReadAllText($receipt)
            if ($text.StartsWith("appPid=$($app.Id)") -or $text.StartsWith('FAIL ')) {
                [IO.File]::WriteAllText("$prefix-runtime-check.txt", $text)
                if ($text.Contains('FAIL ')) { Write-Warning $text }
            }
        }
        $app.Dispose()
    }
}
