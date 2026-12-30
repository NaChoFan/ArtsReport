using ArtsReport.Avalonia.Hosting;
using ArtsReport.Avalonia.Services;

namespace ArtsReport.Avalonia;

/// <summary>供 Windows 原生宿主在当前进程内同步打开产品预览或设计器。</summary>
public static class NativeDialogs
{
    private static int _showing;

    /// <summary>用当前报表显示一个模态窗口。调用期间分派宿主消息，窗口关闭并清理完毕后返回。</summary>
    /// <param name="report">已加载模板并设置数据的报表，由调用方在窗口结束后释放。</param>
    /// <param name="owner">当前调用线程的顶级窗口句柄，零表示无所有者。</param>
    /// <param name="design">为真时打开设计器，否则显示预览。</param>
    /// <exception cref="PlatformNotSupportedException">当前进程不是 Windows。</exception>
    /// <exception cref="InvalidOperationException">窗口服务已替换、调用重入或所有者不属于调用线程。</exception>
    public static void Show(Report report, nint owner, bool design)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("原生模态报表窗口仅支持 Windows 进程。");
        if (report.Windows is not ReportWindowService windows)
            throw new InvalidOperationException("原生窗口需要使用内置的 Avalonia 报表窗口服务。");
        // 模态循环继续派发消息，禁止父窗口在回调期间再次进入同一桌面会话。
        if (Interlocked.CompareExchange(ref _showing, 1, 0) != 0)
            throw new InvalidOperationException("已有原生报表窗口正在运行。");
        try
        {
            using var cancellation = new CancellationTokenSource();
            using var dialog = new NativeDialogOwner(owner);
            windows.NativeOwner = dialog;
            try
            {
                Task operation = NativeDialogDispatcher.RunAsync(() => design
                    ? report.DesignAsync(cancellation.Token)
                    : report.ShowAsync(cancellation.Token));
                dialog.Wait(operation, cancellation);
            }
            finally { windows.NativeOwner = null; }
        }
        finally { Volatile.Write(ref _showing, 0); }
    }
}
