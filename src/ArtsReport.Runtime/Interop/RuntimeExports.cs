using System.Globalization;
using System.Runtime.InteropServices;

namespace ArtsReport.Runtime.Interop;

/// <summary>共享 Native AOT 与 hostfxr 的非托管入口，签名与 artsreport_runtime.h 一致。</summary>
public static class RuntimeExports
{
    /// <summary>查询当前加载的运行时、脚本及桌面能力。</summary>
    /// <returns>运行时能力位掩码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_capabilities")]
    public static int Capabilities()
    {
        int capabilities = 0;
        RuntimeBoundary.Invoke(() => capabilities = RuntimeBoundary.Features);
        return capabilities;
    }

    /// <summary>获取调用线程最后错误。</summary>
    /// <param name="buffer">调用方分配的 UTF-8 缓冲区。</param>
    /// <param name="capacity">含结束符的字节数。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_last_error")]
    public static int LastError(nint buffer, int capacity) =>
        RuntimeBoundary.LastError(buffer, capacity);

    /// <summary>仅执行调用方显式传入的可信脚本，返回标量文本。</summary>
    /// <param name="script">UTF-8 的 C# 正文。</param>
    /// <param name="buffer">调用方分配的 UTF-8 缓冲区。</param>
    /// <param name="capacity">含结束符的字节数。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_execute_script")]
    public static int ExecuteScript(nint script, nint buffer, int capacity) =>
        RuntimeBoundary.Invoke(() =>
        {
            RuntimeBoundary.RequireScripts();
            RuntimeBoundary.Write("", buffer, capacity);
            using Integration.Report report = new();
            report.LoadContentAsync("{\"pages\":[{\"bands\":[]}]}", "script.artsreport.json").GetAwaiter().GetResult();
            object? result = report.ExecuteScriptAsync(RuntimeBoundary.Read(script)).GetAwaiter().GetResult();
            RuntimeBoundary.Write(Convert.ToString(result, CultureInfo.InvariantCulture) ?? "", buffer, capacity);
        });

    /// <summary>从指定模板启动模态窗口，关闭后释放会话。</summary>
    /// <param name="owner">原生所有者窗口句柄。</param>
    /// <param name="mode">一为预览，二为设计。</param>
    /// <param name="path">以零结尾的 UTF-8 文件路径。</param>
    /// <param name="items">可空的 Items 表 UTF-8 数组。</param>
    /// <param name="flags">样本、脚本执行和宿主复用的按位授权。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_dialog")]
    public static int Dialog(nint owner, int mode, nint path, nint items, int flags) =>
        RuntimeBoundary.Invoke(() =>
        {
            using ReportSession session = new();
            session.Load(RuntimeBoundary.Read(path), allowBlank: mode == 2);
            if (items != 0) session.Register("Items", RuntimeBoundary.Read(items));
            session.Show(owner, mode, flags);
        });

    /// <summary>创建不带数据和脚本权限的报表句柄。</summary>
    /// <param name="output">写入报表句柄的指针。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_create")]
    public static int Create(nint output) =>
        RuntimeBoundary.Invoke(() =>
        {
            if (output == 0) throw new ArgumentNullException(nameof(output));
            Marshal.WriteIntPtr(output, ReportHandles.Create());
        });

    /// <summary>释放独占句柄和底层报表。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_destroy")]
    public static int Destroy(nint id) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Destroy(id));

    /// <summary>加载指定模板。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="path">以零结尾的 UTF-8 文件路径。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_load")]
    public static int Load(nint id, nint path) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.Load(RuntimeBoundary.Read(path))));

    /// <summary>注册 JSON 对象数组。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="name">UTF-8 名称。</param>
    /// <param name="rows">UTF-8 JSON 数组。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_register_data")]
    public static int RegisterData(nint id, nint name, nint rows) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.Register(RuntimeBoundary.Read(name), RuntimeBoundary.Read(rows))));

    /// <summary>设置文本参数。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="name">UTF-8 名称。</param>
    /// <param name="value">UTF-8 参数值。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_set_parameter")]
    public static int SetParameter(nint id, nint name, nint value) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.SetParameter(RuntimeBoundary.Read(name), RuntimeBoundary.Read(value))));

    /// <summary>设置调用方允许共享进程状态的显式信任范围。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="key">受信任范围标识，空指针清除。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_set_host_key")]
    public static int SetHostKey(nint id, nint key) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.SetScope(key == 0 ? null : RuntimeBoundary.Read(key))));

    /// <summary>生成准备页，按标志显式授权脚本。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="flags">样本、脚本执行和宿主复用的按位授权。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_prepare")]
    public static int Prepare(nint id, int flags) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.Prepare(flags)));

    /// <summary>显示已装载报表的模态窗口。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="owner">原生所有者窗口句柄。</param>
    /// <param name="mode">一为预览，二为设计。</param>
    /// <param name="flags">样本、脚本执行和宿主复用的按位授权。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_show_dialog")]
    public static int ShowDialog(nint id, nint owner, int mode, int flags) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.Show(owner, mode, flags)));

    /// <summary>经宿主显式请求将当前报表送至选定打印队列，不继承脚本执行授权。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="printer">指定队列的 UTF-8 名称，空指针沿用模板和系统默认值。</param>
    /// <param name="copies">单次作业份数。</param>
    /// <returns>零表示已提交，不代表已出纸。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_print")]
    public static int Print(nint id, nint printer, int copies) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.Print(printer == 0 ? null : RuntimeBoundary.Read(printer), copies)));

    /// <summary>导出本次已准备的页面。</summary>
    /// <param name="id">本库创建的报表句柄。</param>
    /// <param name="path">以零结尾的 UTF-8 文件路径。</param>
    /// <param name="format">一为 PDF，二为 HTML。</param>
    /// <returns>零表示成功，其他值为运行时错误码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "ar_export_prepared")]
    public static int ExportPrepared(nint id, nint path, int format) =>
        RuntimeBoundary.Invoke(() => ReportHandles.Use(id, report => report.Export(RuntimeBoundary.Read(path), format)));
}
