using System.Runtime.InteropServices;

namespace NativeSmokeTest.Interop;

/// <summary>持有示例加载的打印动态库句柄，按 C ABI 调用原生接口并检查返回码。</summary>
internal sealed class NativeReportLibrary : IDisposable
{
    private readonly IntPtr _handle;
    private readonly FaGetPrinters _getPrinters;
    private readonly FaRenderPreviewHtml _renderPreviewHtml;
    private readonly FaExportPdf _exportPdf;
    private readonly FaPrintPdf _printPdf;
    private readonly FaLastError _lastError;

    private NativeReportLibrary(IntPtr handle)
    {
        _handle = handle;
        _getPrinters = LoadDelegate<FaGetPrinters>("fa_get_printers");
        _renderPreviewHtml = LoadDelegate<FaRenderPreviewHtml>("fa_render_preview_html");
        _exportPdf = LoadDelegate<FaExportPdf>("fa_export_pdf");
        _printPdf = LoadDelegate<FaPrintPdf>("fa_print_pdf");
        _lastError = LoadDelegate<FaLastError>("fa_last_error");
    }

    /// <summary>加载指定文件并绑定示例需要的原生入口。</summary>
    /// <param name="libraryPath">当前平台的打印动态库路径。</param>
    /// <returns>负责卸载该库的示例包装器。</returns>
    public static NativeReportLibrary Load(string libraryPath)
    {
        if (!NativeLibrary.TryLoad(libraryPath, out IntPtr handle))
        {
            throw new InvalidOperationException($"无法加载 Native 动态库：{libraryPath}");
        }

        return new NativeReportLibrary(handle);
    }

    /// <summary>查询系统打印机列表，不提交打印任务。</summary>
    /// <returns>原生库返回的打印机列表 JSON。</returns>
    public string GetPrinters()
    {
        return WithBuffer(4096, buffer =>
        {
            int result = _getPrinters(buffer.Pointer, buffer.Size);
            ThrowIfFailed(result);
            return buffer.ReadString();
        });
    }

    /// <summary>按给定模板、业务数据和原生选项将 HTML 预览写入指定文件。</summary>
    public void RenderPreviewHtml(string template, string? dataJson, string outputPath, string optionsJson)
    {
        int result = _renderPreviewHtml(template, dataJson, outputPath, optionsJson);
        ThrowIfFailed(result);
    }

    /// <summary>按给定模板、业务数据和原生选项导出 PDF 文件。</summary>
    public void ExportPdf(string template, string? dataJson, string outputPath, string optionsJson)
    {
        int result = _exportPdf(template, dataJson, outputPath, optionsJson);
        ThrowIfFailed(result);
    }

    /// <summary>向指定设备提交 PDF 打印任务，省略打印机名称时使用系统默认设备。</summary>
    public void PrintPdf(string pdfPath, string? printerName = null, string? optionsJson = null)
    {
        int result = _printPdf(pdfPath, printerName, optionsJson);
        ThrowIfFailed(result);
    }

    /// <summary>卸载当前动态库，此后不得再调用已绑定的入口。</summary>
    public void Dispose()
    {
        NativeLibrary.Free(_handle);
    }

    private TDelegate LoadDelegate<TDelegate>(string entryPoint)
        where TDelegate : Delegate
    {
        IntPtr pointer = NativeLibrary.GetExport(_handle, entryPoint);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(pointer);
    }

    private void ThrowIfFailed(int result)
    {
        if (result == 0)
        {
            return;
        }

        string message = WithBuffer(1024, buffer =>
        {
            int errorResult = _lastError(buffer.Pointer, buffer.Size);
            return errorResult == 0 ? buffer.ReadString() : $"错误码 {result}";
        });

        throw new InvalidOperationException(message);
    }

    private static TResult WithBuffer<TResult>(int size, Func<NativeBuffer, TResult> action)
    {
        using NativeBuffer buffer = NativeBuffer.Allocate(size);
        return action(buffer);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaGetPrinters(IntPtr buffer, int bufferSize);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaRenderPreviewHtml(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string templateContent,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? dataJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string outputPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? optionsJson);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaExportPdf(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string templateContent,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? dataJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string outputPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? optionsJson);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaPrintPdf(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pdfPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? printerName,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? optionsJson);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaLastError(IntPtr buffer, int bufferSize);
}
