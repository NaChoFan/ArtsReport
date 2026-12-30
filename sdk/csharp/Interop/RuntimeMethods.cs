using System.Runtime.InteropServices;

namespace ArtsReport.NativeSdk.Interop;

/// <summary>双运行时的 UTF-8 C 接口。仅从显式选定的库装载，不回退到全局搜索。</summary>
internal static unsafe partial class RuntimeMethods
{
    private const string Library = "ArtsReport.Runtime";
    private static readonly object Gate = new();
    private static string? _path;

    /// <summary>进程内首次调用固定组件的完整路径，禁止替换和卸载持有活动句柄的运行库。</summary>
    /// <param name="path">本机动态库路径。</param>
    internal static void Bind(string path)
    {
        string absolute = Path.GetFullPath(path);
        lock (Gate)
        {
            if (_path != null)
            {
                if (!string.Equals(_path, absolute, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    throw new InvalidOperationException("当前进程已加载另一套报表运行时。");
                return;
            }

            nint module = NativeLibrary.Load(absolute);
            NativeLibrary.SetDllImportResolver(typeof(RuntimeMethods).Assembly, (name, _, _) => name == Library ? module : 0);
            _path = absolute;
        }
    }

    /// <summary>查询运行模式和可选组件。</summary>
    [LibraryImport(Library, EntryPoint = "ar_capabilities")]
    internal static partial int Capabilities();

    /// <summary>在出错线程读取 UTF-8 诊断。</summary>
    [LibraryImport(Library, EntryPoint = "ar_last_error")]
    internal static partial int LastError(byte* buffer, int capacity);

    /// <summary>分配独占的报表句柄。</summary>
    [LibraryImport(Library, EntryPoint = "ar_create")]
    internal static partial int Create(out nint report);

    /// <summary>关闭会话并回收报表句柄。</summary>
    [LibraryImport(Library, EntryPoint = "ar_destroy")]
    internal static partial int Destroy(nint report);

    /// <summary>设置或清空信任域标识，不授予执行权限。</summary>
    [LibraryImport(Library, EntryPoint = "ar_set_host_key", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SetHostKey(nint report, string? key);

    /// <summary>加载指定的模板文件。</summary>
    [LibraryImport(Library, EntryPoint = "ar_load", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Load(nint report, string path);

    /// <summary>按名称注册 JSON 明细数组。</summary>
    [LibraryImport(Library, EntryPoint = "ar_register_data", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int RegisterData(nint report, string name, string rows);

    /// <summary>设置字符串参数。</summary>
    [LibraryImport(Library, EntryPoint = "ar_set_parameter", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SetParameter(nint report, string name, string value);

    /// <summary>按本次授权准备报表。</summary>
    [LibraryImport(Library, EntryPoint = "ar_prepare")]
    internal static partial int Prepare(nint report, int flags);

    /// <summary>导出已有准备页，保留同名文件。</summary>
    [LibraryImport(Library, EntryPoint = "ar_export_prepared", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Export(nint report, string path, int format);

    /// <summary>使用当前会话打开模态窗口。</summary>
    [LibraryImport(Library, EntryPoint = "ar_show_dialog")]
    internal static partial int ShowDialog(nint report, nint owner, int mode, int flags);

    /// <summary>从文件直接打开模态窗口。</summary>
    [LibraryImport(Library, EntryPoint = "ar_dialog", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Dialog(nint owner, int mode, string path, string? items, int flags);

    /// <summary>向选定队列提交单个作业。</summary>
    [LibraryImport(Library, EntryPoint = "ar_print", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Print(nint report, string? printer, int copies);

    /// <summary>显式执行可信脚本，结果缓冲区容量不足时不得自动重试。</summary>
    [LibraryImport(Library, EntryPoint = "ar_execute_script", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ExecuteScript(string script, byte* buffer, int capacity);
}
