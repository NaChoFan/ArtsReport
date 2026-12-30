using System.Runtime.InteropServices;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>Windows 原生模态会话使用的窗口和消息接口。句柄使用指针宽度，BOOL 保留原生整数。</summary>
internal static class NativeWindowMethods
{
    /// <summary>获取调用线程的系统编号，用于确认宿主窗口归属。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    internal static extern uint GetCurrentThreadId();

    /// <summary>查询窗口的创建线程，无效句柄返回零。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern uint GetWindowThreadProcessId(nint window, out uint process);

    /// <summary>按指定关系取得祖先窗口，模态会话只接受顶级所有者。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint GetAncestor(nint window, uint flags);

    /// <summary>核对原焦点控件是否仍在所有者窗口内。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int IsChild(nint parent, nint child);

    /// <summary>查询原生窗口进入会话前是否接受用户输入。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int IsWindowEnabled(nint window);

    /// <summary>切换所有者输入状态，返回值表示此前是否禁用。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int EnableWindow(nint window, int enabled);

    /// <summary>激活当前线程的宿主窗口，不抢占其他应用的前台权限。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint SetActiveWindow(nint window);

    /// <summary>取得当前输入队列中的焦点控件。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint GetFocus();

    /// <summary>把键盘焦点交还给原控件。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint SetFocus(nint window);

    /// <summary>查询系统实际登记的窗口所有者。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint GetWindow(nint window, uint command);

    /// <summary>设置顶级产品窗口的所有者，返回此前的窗口属性值。</summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern nint SetWindowLongPtrW(nint window, int index, nint value);

    /// <summary>32 位 user32 将指针宽度的窗口属性写入函数导出为 SetWindowLongW。</summary>
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern int SetWindowLongW(nint window, int index, int value);

    /// <summary>同时等待一个任务信号和宿主队列的新消息，时限按毫秒计。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern uint MsgWaitForMultipleObjectsEx(uint count, ref nint handles, uint timeout, uint mask, uint flags);

    /// <summary>从当前线程队列取出一条消息，队列为空时返回零。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int PeekMessageW(out NativeWindowMessage message, nint window, uint first, uint last, uint flags);

    /// <summary>将键盘消息翻译成字符消息，供原生宿主正常处理。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern int TranslateMessage(ref NativeWindowMessage message);

    /// <summary>向目标窗口过程分派一条已取出的消息。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern nint DispatchMessageW(ref NativeWindowMessage message);

    /// <summary>重新投递模态等待期间收到的宿主退出码。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern void PostQuitMessage(int code);
}
