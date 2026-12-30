using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using static ArtsReport.Avalonia.Hosting.NativeWindowMethods;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>在调用线程管理 Win32 所有者状态，由 Avalonia 线程将实际报表窗口挂到该所有者。</summary>
internal sealed class NativeDialogOwner : IDisposable
{
    private readonly nint _owner;
    private readonly bool _restore;
    private readonly nint _focus;

    /// <summary>确认句柄属于调用线程，记录原有焦点并仅禁用原来可操作的主窗口。</summary>
    /// <param name="owner">宿主的顶级 HWND，零表示独立窗口。</param>
    /// <exception cref="InvalidOperationException">句柄无效、指向子控件或不属于调用线程。</exception>
    internal NativeDialogOwner(nint owner)
    {
        _owner = owner;
        if (owner == 0) return;
        if (!IsCurrentOwner())
            throw new InvalidOperationException("报表所有者必须是当前线程的有效顶级窗口。");
        _restore = IsWindowEnabled(owner) != 0;
        _focus = GetFocus();
        if (_restore) EnableWindow(owner, 0);
    }

    /// <summary>检查所有者是否仍为本线程的顶级窗口，避免关窗期间操作已失效的句柄。</summary>
    /// <returns>原生调用线程仍拥有该顶级窗口时为真。</returns>
    private bool IsCurrentOwner() =>
        GetWindowThreadProcessId(_owner, out _) == GetCurrentThreadId() && GetAncestor(_owner, 2) == _owner;

    /// <summary>将产品窗口按原生所有者显示，沿用其原有的打开、关闭、异步加载和保存处理。</summary>
    /// <param name="window">本次新建的预览或设计窗口。</param>
    /// <returns>收到窗口最终关闭通知后完成，取消关闭时继续等待。</returns>
    internal async Task ShowAsync(Window window)
    {
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        if (window is Views.DesignerWindow designer) designer.ConfigureNativeWebView();
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            if (_owner != 0)
            {
                window.ShowInTaskbar = false;
                Bind(window);
            }
            window.Show();
            if (!closed.Task.IsCompleted && _owner != 0)
            {
                // 部分平台后端在 Show 时重新应用窗口样式和所有者，显示后再核对一次实际 HWND。
                Bind(window);
                window.Activate();
            }
            await closed.Task;
        }
        catch
        {
            if (!closed.Task.IsCompleted) window.Close();
            throw;
        }
    }

    /// <summary>建立顶级窗口间的所有权，不把产品界面改成宿主客户区的子控件。</summary>
    /// <param name="window">已创建原生句柄的产品窗口。</param>
    /// <exception cref="Win32Exception">系统拒绝设置所有者或未建立预期的窗口关系。</exception>
    private void Bind(Window window)
    {
        nint handle = window.TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0) throw new InvalidOperationException("未获得报表窗口句柄。");
        const uint ownerCommand = 4; // GW_OWNER
        if (GetWindow(handle, ownerCommand) == _owner) return;
        const int ownerIndex = -8; // GWLP_HWNDPARENT
        if (Environment.Is64BitProcess) SetWindowLongPtrW(handle, ownerIndex, _owner);
        else SetWindowLongW(handle, ownerIndex, (int)_owner);
        int error = Marshal.GetLastWin32Error();
        if (GetWindow(handle, ownerCommand) != _owner)
            throw new Win32Exception(error, "无法设置报表窗口所有者。");
    }

    /// <summary>调用方同步等待窗口时持续分派 Win32 消息。宿主退出时先取消窗口，再将退出码交还外层循环。</summary>
    /// <param name="operation">包含全部界面清理工作的异步任务。</param>
    /// <param name="cancellation">本次窗口独占的取消源，所有者销毁或接到 WM_QUIT 时触发。</param>
    internal void Wait(Task operation, CancellationTokenSource cancellation)
    {
        int? exitCode = null;
        WaitHandle signal = ((IAsyncResult)operation).AsyncWaitHandle;
        nint handle = signal.SafeWaitHandle.DangerousGetHandle();
        try
        {
            while (!operation.IsCompleted)
            {
                // QS_ALLINPUT 和 MWMO_INPUTAVAILABLE 兼顾普通消息、跨线程发送及先前已查看的消息。
                uint result = MsgWaitForMultipleObjectsEx(1, ref handle, 100, 0x04FF, 4);
                if (result == uint.MaxValue)
                {
                    cancellation.Cancel();
                    Thread.Sleep(1);
                }
                while (!operation.IsCompleted && PeekMessageW(out NativeWindowMessage message, 0, 0, 0, 1) != 0)
                {
                    if (message.Id == 0x0012) // WM_QUIT 必须留给应用自身处理。
                    {
                        exitCode ??= unchecked((int)message.WParam);
                        cancellation.Cancel();
                        continue;
                    }
                    TranslateMessage(ref message);
                    DispatchMessageW(ref message);
                }
                if (_owner != 0 && !IsCurrentOwner()) cancellation.Cancel();
            }
            operation.GetAwaiter().GetResult();
        }
        finally
        {
            GC.KeepAlive(signal);
            if (exitCode.HasValue) PostQuitMessage(exitCode.Value);
        }
    }

    /// <summary>仅在主窗口仍有效且进入前允许操作时恢复输入、激活和原控件焦点。</summary>
    public void Dispose()
    {
        if (!_restore || !IsCurrentOwner()) return;
        EnableWindow(_owner, 1);
        SetActiveWindow(_owner);
        if (_focus == _owner || IsChild(_owner, _focus) != 0) SetFocus(_focus);
    }
}
