using System.Text;
using ArtsReport.NativeSdk.Interop;

namespace ArtsReport.NativeSdk;

/// <summary>双运行时 C 接口的单份报表。使用结束后释放句柄，动态库保留至进程结束。</summary>
public sealed class NativeReport : IDisposable
{
    private nint _id;

    /// <summary>加载指定运行库并创建报表。每个进程只选择一种实现。</summary>
    /// <param name="libraryPath">与当前进程位宽一致的 ArtsReport.Runtime 动态库。</param>
    /// <exception cref="NativeCallException">入口初始化或报表句柄创建失败。</exception>
    public NativeReport(string libraryPath)
    {
        RuntimeMethods.Bind(libraryPath);
        Check(RuntimeMethods.Create(out _id));
    }

    /// <summary>获取有效句柄，已关闭的报表不可用于任何后续调用。</summary>
    private nint Id => _id != 0 ? _id : throw new ObjectDisposedException(nameof(NativeReport));

    /// <summary>实际能力位。1 为 AOT，2 为 JIT，4 为脚本，8 为桌面。</summary>
    public int Capabilities => RuntimeMethods.Capabilities();

    /// <summary>装载模板并清除前一份报表的状态。</summary>
    /// <param name="path">可读的模板文件。</param>
    public void Load(string path) => Check(RuntimeMethods.Load(Id, Text(path)));

    /// <summary>注册明细数组，不自动授权设计器读取数据。</summary>
    /// <param name="name">数据源名称。</param>
    /// <param name="rows">由行对象组成的 JSON 数组。</param>
    public void RegisterData(string name, string rows) => Check(RuntimeMethods.RegisterData(Id, Text(name), Text(rows)));

    /// <summary>设置文本参数并使原有的准备页失效。</summary>
    /// <param name="name">参数名。</param>
    /// <param name="value">本次报表的值。</param>
    public void SetParameter(string name, string value) => Check(RuntimeMethods.SetParameter(Id, Text(name), Text(value)));

    /// <summary>指定宿主信任范围。设置键本身不会授权执行模板脚本。</summary>
    /// <param name="key">按租户、模板和引用版本区分的可信标识，空引用关闭复用。</param>
    public void SetHostKey(string? key) => Check(RuntimeMethods.SetHostKey(Id, key == null ? null : Text(key)));

    /// <summary>应用绑定数据并完成分页。</summary>
    /// <param name="flags">默认不执行脚本。仅为可信模板设置授权和复用标志。</param>
    public void Prepare(ReportFlags flags = ReportFlags.None) => Check(RuntimeMethods.Prepare(Id, (int)flags));

    /// <summary>将准备页导出为 PDF，已存在的文件保持不变。</summary>
    /// <param name="path">新文件路径。</param>
    public void ExportPdf(string path) => Check(RuntimeMethods.Export(Id, Text(path), 1));

    /// <summary>将准备页导出为 HTML，不重新执行脚本。</summary>
    /// <param name="path">新文件路径。</param>
    public void ExportHtml(string path) => Check(RuntimeMethods.Export(Id, Text(path), 2));

    /// <summary>在调用进程中预览报表，关闭窗口后返回。</summary>
    /// <param name="owner">调用线程的顶级 HWND，零表示没有所有者。</param>
    /// <param name="flags">本次脚本授权。</param>
    public void Preview(nint owner = 0, ReportFlags flags = ReportFlags.None) =>
        Check(RuntimeMethods.ShowDialog(Id, owner, 1, (int)flags));

    /// <summary>打开模态设计器。只有显式允许样本时传递明细。</summary>
    /// <param name="owner">调用线程的顶级 HWND。</param>
    /// <param name="flags">本次的设计样本及脚本授权。</param>
    public void Design(nint owner = 0, ReportFlags flags = ReportFlags.None) =>
        Check(RuntimeMethods.ShowDialog(Id, owner, 2, (int)flags));

    /// <summary>直接从文件预览或设计，不改变当前句柄的状态。设计时可使用尚不存在的模板路径。</summary>
    /// <param name="path">本机模板路径。</param>
    /// <param name="design">是否进入设计器。</param>
    /// <param name="items">供 Items 表使用的可选 JSON 数组。</param>
    /// <param name="owner">调用线程的顶级 HWND。</param>
    /// <param name="flags">单次样本和执行授权。</param>
    public void Dialog(string path, bool design, string? items = null, nint owner = 0, ReportFlags flags = ReportFlags.None)
    {
        _ = Id;
        Check(RuntimeMethods.Dialog(owner, design ? 2 : 1, Text(path), items == null ? null : Text(items), (int)flags));
    }

    /// <summary>提交一次打印作业，请勿隐式重试。</summary>
    /// <param name="printer">指定队列，空引用沿用模板或默认队列。</param>
    /// <param name="copies">份数，1 至 999。</param>
    public void Print(string? printer = null, int copies = 1) =>
        Check(RuntimeMethods.Print(Id, printer == null ? null : Text(printer), copies));

    /// <summary>仅执行应用明确传入的可信脚本，不改变后续报表的权限。容量不足不会重放。</summary>
    /// <param name="source">C# 脚本正文。</param>
    /// <param name="capacity">结果缓冲区字节数，包含结尾零。</param>
    /// <returns>UTF-8 标量文本。</returns>
    public unsafe string ExecuteScript(string source, int capacity = 65536)
    {
        _ = Id;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        byte[] bytes = new byte[capacity];
        fixed (byte* data = bytes)
            Check(RuntimeMethods.ExecuteScript(Text(source), data, bytes.Length));
        return Decode(bytes);
    }

    /// <summary>拒绝会被 C 字符串截断的参数。</summary>
    /// <param name="value">传给本机接口的字符串。</param>
    /// <returns>原始无零字符的文本。</returns>
    private static string Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0')) throw new ArgumentException("字符串不能包含零字符。", nameof(value));
        return value;
    }

    /// <summary>在当前线程立即取出错误，不覆盖原始返回码。</summary>
    /// <param name="status">原生调用返回码。</param>
    private static unsafe void Check(int status)
    {
        if (status == 0) return;
        byte[] bytes = new byte[65536];
        fixed (byte* data = bytes)
        {
            string error = RuntimeMethods.LastError(data, bytes.Length) == 0 ? Decode(bytes) : $"原生报表错误 {status}";
            throw new NativeCallException(status, error);
        }
    }

    /// <summary>只解码到首个终止字节。</summary>
    /// <param name="bytes">调用方分配的输出缓冲区。</param>
    /// <returns>已解码的文本。</returns>
    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes.AsSpan(0, Array.IndexOf(bytes, (byte)0)));

    /// <summary>重复释放无副作用。窗口打开期间不可释放同一句柄。</summary>
    public void Dispose()
    {
        if (_id == 0) return;
        Check(RuntimeMethods.Destroy(_id));
        _id = 0;
    }
}
