# 对无主窗的语言示例进行真实 UI 验收。每个动作单独启动宿主，只关闭本次进程的指定报表窗口。
# 例如 -RuntimeDirectory <目录> -Exe java -Arguments @('--enable-preview','--enable-native-access=ALL-UNNAMED','-cp',<绝对目录>,'Sales') -Language Java -EvidenceDirectory <目录>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][Alias('Directory')][string]$RuntimeDirectory,
    [Parameter(Mandatory)][Alias('Executable')][string]$Exe,
    [Alias('PrefixArguments')][string[]]$Arguments = @(),
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_+.-]*$')][string]$Language,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [ValidateSet('AOT','JIT')][string]$Mode,
    [string]$InputDirectory = "$PSScriptRoot/../../demo/Native",
    [ValidateSet('preview','design')][string[]]$Actions = @('preview','design'),
    [ValidateRange(20,600)][int]$TimeoutSeconds = 150
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw '请使用 Windows x64 PowerShell 7。' }
if ($Arguments -contains 'print' -or !$Actions.Count) { throw '本脚本只支持 preview 和 design。' }
$root = (Resolve-Path -LiteralPath $RuntimeDirectory).ProviderPath
$library = (Resolve-Path -LiteralPath "$root/ArtsReport.Runtime.dll").ProviderPath
$detected = if (Test-Path -LiteralPath "$root/ArtsReport.Runtime.Managed.dll") { 'JIT' } else { 'AOT' }
if ($Mode -and $Mode -ne $detected) { throw "指定模式 $Mode 与目录实际模式 $detected 不符。" }
$Mode = $detected
$program = (Get-Command -Name $Exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$inputs = (Resolve-Path -LiteralPath $InputDirectory).ProviderPath
$evidence = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($EvidenceDirectory)).FullName
$run = [IO.Directory]::CreateDirectory((Join-Path $evidence "$Language-$Mode-$(Get-Date -Format yyyyMMdd-HHmmss-fff)")).FullName
Write-Output "验收目录 $run"

Add-Type -AssemblyName System.Drawing.Common
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (!('ArtsReportLanguageCheck' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class ArtsReportLanguageCheck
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
    public static bool CloseDialog(int pid, string title, IntPtr hwnd)
    {
        return hwnd!=IntPtr.Zero && Find(pid, title)==hwnd && ProcessId(hwnd)==pid &&
            GetWindow(hwnd, 4)==IntPtr.Zero && IsWindowEnabled(hwnd) &&
            PostMessageW(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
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

function Save-ReportWindow([IntPtr]$Handle, [string]$Path, [bool]$Ready) {
    $area = [ArtsReportLanguageCheck]::Bounds($Handle)
    # 略去系统不可见的调整大小边框。WebView 是合成子窗口，优先采集真实合成后的屏幕像素。
    $left = $area.Left + 14
    $top = $area.Top + 15
    $width = $area.Right - $left - 14
    $height = $area.Bottom - $top - 15
    if ($width -lt 400 -or $height -lt 240) { return }
    $visible = [ArtsReportLanguageCheck]::OwnsArea($Handle, $left, $top, $width, $height)
    $bitmap = [Drawing.Bitmap]::new($width, $height)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        try {
            if ($visible) {
                $graphics.CopyFromScreen($left, $top, 0, 0, $bitmap.Size)
                if (![ArtsReportLanguageCheck]::OwnsArea($Handle, $left, $top, $width, $height)) { return }
            } else {
                $dc = $graphics.GetHdc()
                try { if (![ArtsReportLanguageCheck]::PrintWindow($Handle, $dc, 2)) { return } }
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
        if ($ink -lt 15 -or $paper -lt 180 -or $heading -lt 60) { return }
        if (!$Ready -and ($heading -lt 100 -or $ink -lt 80)) { return }
        $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
        return [ordered]@{ capture = $(if ($visible) {'screen'} else {'window'}); textReady=$Ready; ink=$ink; paper=$paper; salesHeader=$heading }
    } finally { $bitmap.Dispose() }
}

function Wait-LanguageDialog([Diagnostics.Process]$App, [string]$Action, [string]$Title, [string]$OutputPath) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $status = ''
    $firstSeen = $null
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        if ($App.HasExited) { throw "等待 $Action 时宿主提前退出，退出码 $($App.ExitCode)。" }
        $handle = [ArtsReportLanguageCheck]::Find($App.Id, $Title)
        if ($handle -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 120; continue }
        if ($null -eq $firstSeen) { $firstSeen = $timer.ElapsedMilliseconds }
        $owner = [ArtsReportLanguageCheck]::GetWindow($handle, 4)
        if ($owner -ne [IntPtr]::Zero) { throw "$Action 出现意外的原生所有者 $owner。" }
        $status = Get-ReportWindowText $handle
        $ready = if ($Action -eq 'design') {
            $status -match '保存将写入模板文件|新模板保存到程序目录'
        } else {
            $status -match '已显示整单|第\s*1\s*/\s*[1-9]\d*\s*页'
        }
        # 截取首屏绘制后的真实画面。UIA 不可用时须等图像包含销售模板表头和正文。
        if ($ready -or $timer.ElapsedMilliseconds - $firstSeen -gt 8000) {
            Start-Sleep -Milliseconds 450
            $capture = Save-ReportWindow $handle $OutputPath $ready
            if ($capture) {
                if ($App.HasExited -or ![ArtsReportLanguageCheck]::CloseDialog($App.Id, $Title, $handle)) {
                    throw "$Action 的进程、窗口标题或所有权已改变，未能关闭指定窗口。"
                }
                return [ordered]@{ title=$Title; pid=$App.Id; hwnd=$handle.ToInt64(); owner=$owner.ToInt64()
                    image=$capture; elapsedMs=$timer.ElapsedMilliseconds }
            }
        }
        Start-Sleep -Milliseconds 450
    }
    throw "等待 $Action 窗口或销售清单内容超时。$($status.Substring(0,[Math]::Min(240,$status.Length)))"
}

function Invoke-LanguageDialog([string]$Action) {
    $folder = [IO.Directory]::CreateDirectory((Join-Path $run $Action)).FullName
    $title = if ($Action -eq 'preview') { 'ArtsReport · 报表预览' } else { 'ArtsReport · 报表设计器' }
    Copy-Item -LiteralPath "$inputs/hello.artsreport.json","$inputs/items.json" -Destination $folder
    $templateHash = (Get-FileHash -LiteralPath "$folder/hello.artsreport.json").Hash
    $start = [Diagnostics.ProcessStartInfo]::new($program)
    $start.WorkingDirectory = $folder
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardOutput = $true
    $start.Environment['ARTSREPORT_RUNTIME_DIR'] = $root
    $start.Environment['WEBVIEW2_USER_DATA_FOLDER'] = Join-Path $folder 'webview2'
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $start.ArgumentList.Add($Action)
    $app = [Diagnostics.Process]::Start($start)
    try {
        $stderr = $app.StandardError.ReadToEndAsync()
        $stdout = $app.StandardOutput.ReadToEndAsync()
        $record = Wait-LanguageDialog $app $Action $title "$run/$Action.png"
        if (!$app.WaitForExit(30000)) { throw "$Action 关闭后程序未退出。" }
        if ($app.ExitCode -ne 0) { throw "$Action 的返回码异常 $($app.ExitCode)。" }
        if ((Get-FileHash -LiteralPath "$folder/hello.artsreport.json").Hash -cne $templateHash) {
            throw "$Action 修改了隔离的模板副本。"
        }
        $record.exitCode = $app.ExitCode
        $record.templateSha256 = $templateHash
        return $record
    } finally {
        # 不按进程名或模糊标题关闭窗口，超时也只处理本脚本直接启动的程序实例。
        if (!$app.HasExited) { $app.Kill(); [void]$app.WaitForExit(5000) }
        if ($stdout -and $stdout.Wait(5000)) { [IO.File]::WriteAllText("$run/$Action.stdout.log",$stdout.Result) }
        if ($stderr -and $stderr.Wait(5000)) {
            [IO.File]::WriteAllText("$run/$Action.stderr.log",$stderr.Result)
            if ($stderr.Result.Trim()) { Write-Warning $stderr.Result.Trim() }
        }
        $app.Dispose()
    }
}

$previousDpi = [ArtsReportLanguageCheck]::SetThreadDpiAwarenessContext(-4)
try {
    $result = [ordered]@{ language=$Language; mode=$Mode; exe=$program; runtime=$root; sha256=(Get-FileHash -LiteralPath $library).Hash }
    foreach ($action in $Actions) {
        $result[$action] = Invoke-LanguageDialog $action
        Write-Output "$Language $Mode $action PASS pid=$($result[$action].pid)"
    }
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$run/windows.json" -Encoding utf8
} finally {
    if ($previousDpi -ne [IntPtr]::Zero) { [void][ArtsReportLanguageCheck]::SetThreadDpiAwarenessContext($previousDpi) }
}
