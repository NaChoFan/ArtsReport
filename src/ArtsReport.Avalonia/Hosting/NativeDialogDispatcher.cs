using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>让原生宿主的预览和 WebView 共用一个常驻 STA 调度器，不改变宿主线程的 COM 单元。</summary>
[SupportedOSPlatform("windows")]
internal static class NativeDialogDispatcher
{
    private static readonly TaskCompletionSource<Dispatcher> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly TaskCompletionSource Stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly Lazy<Task<Dispatcher>> Started = new(Start);

    /// <summary>在产品界面线程调用报表入口，同时观察调度器异常，避免宿主等待已退出的消息循环。</summary>
    /// <param name="show">完整窗口会话，包括异步加载、保存及关闭清理。</param>
    /// <returns>窗口正常关闭时完成，初始化或界面循环失败时传播原始错误。</returns>
    internal static async Task RunAsync(Func<Task> show)
    {
        Dispatcher dispatcher = await Started.Value.ConfigureAwait(false);
        if (Stopped.Task.IsCompleted) await Stopped.Task.ConfigureAwait(false);
        Task operation = dispatcher.InvokeAsync(show);
        Task completed = await Task.WhenAny(operation, Stopped.Task).ConfigureAwait(false);
        await completed.ConfigureAwait(false);
    }

    /// <summary>原生宿主首次调用时创建独立 STA。后续窗口复用同一线程，关闭窗口不退出 Avalonia。</summary>
    /// <returns>仅在平台初始化完成后提供的界面调度器。</returns>
    private static Task<Dispatcher> Start()
    {
        Thread thread = new(Run) { IsBackground = true, Name = "ArtsReport.Avalonia" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return Ready.Task;
    }

    /// <summary>建立原生调用专用的桌面平台和主题。所有异常通过等待任务传回调用方，不能越过线程入口。</summary>
    private static void Run()
    {
        try
        {
            AppBuilder.Configure<global::Avalonia.Application>().UsePlatformDetect().SetupWithoutStarting();
            global::Avalonia.Application.Current!.Styles.Add(new FluentTheme());
            Ready.TrySetResult(Dispatcher.UIThread);
            Dispatcher.UIThread.MainLoop(CancellationToken.None);
            Stopped.TrySetException(new InvalidOperationException("报表窗口调度器已关闭。"));
        }
        catch (Exception error)
        {
            if (!Ready.TrySetException(error)) Stopped.TrySetException(error);
        }
    }
}
