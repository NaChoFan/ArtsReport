using System.Runtime.InteropServices;
using ArtsReport.NativeSdk.Interop;

namespace ArtsReport.NativeSdk;

/// <summary>
/// 提供 ArtsReport Native 动态库的 C# P/Invoke 封装。
/// </summary>
public sealed class ArtsReportNativeClient : IDisposable
{
    private readonly IntPtr _handle;
    private readonly FaGetPrinters _getPrinters;
    private readonly FaPrintPdf _printPdf;
    private readonly FaRenderPreviewHtml _renderPreviewHtml;
    private readonly FaExportPdf _exportPdf;
    private readonly FaLastError _lastError;
    private bool _disposed;

    private ArtsReportNativeClient(IntPtr handle)
    {
        _handle = handle;
        _getPrinters = LoadDelegate<FaGetPrinters>("fa_get_printers");
        _printPdf = LoadDelegate<FaPrintPdf>("fa_print_pdf");
        _renderPreviewHtml = LoadDelegate<FaRenderPreviewHtml>("fa_render_preview_html");
        _exportPdf = LoadDelegate<FaExportPdf>("fa_export_pdf");
        _lastError = LoadDelegate<FaLastError>("fa_last_error");
    }

    /// <summary>
    /// 加载指定路径的 Native 动态库。
    /// </summary>
    /// <param name="libraryPath">动态库路径或系统可解析的库名。</param>
    /// <returns>已加载的 Native 客户端。</returns>
    public static ArtsReportNativeClient Load(string libraryPath)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            throw new ArgumentException("Native 动态库路径不能为空。", nameof(libraryPath));
        }

        if (!NativeLibrary.TryLoad(libraryPath, out IntPtr handle))
        {
            throw new InvalidOperationException($"无法加载 Native 动态库：{libraryPath}");
        }

        return new ArtsReportNativeClient(handle);
    }

    /// <summary>
    /// 使用当前平台默认动态库名加载 Native 客户端。
    /// </summary>
    /// <returns>已加载的 Native 客户端。</returns>
    public static ArtsReportNativeClient LoadDefault()
    {
        return Load(ResolveDefaultLibraryName());
    }

    /// <summary>
    /// 查询打印机列表，返回 Native 动态库生成的 JSON 数组。
    /// </summary>
    /// <returns>打印机 JSON 数组。</returns>
    public string GetPrintersJson()
    {
        EnsureNotDisposed();
        return ReadWithGrowingBuffer(buffer => _getPrinters(buffer.Pointer, buffer.Size));
    }

    /// <summary>
    /// 打印指定 PDF 文件。
    /// </summary>
    /// <param name="pdfPath">PDF 文件路径。</param>
    /// <param name="printerName">打印机名称。为空时使用默认打印机。</param>
    /// <param name="options">打印选项。</param>
    public void PrintPdf(string pdfPath, string? printerName = null, NativePrintOptions? options = null)
    {
        EnsureNotDisposed();
        ThrowIfFailed(_printPdf(pdfPath, printerName, NativeOptionsJsonContext.Serialize(options)));
    }

    /// <summary>
    /// 从模板和 JSON 数据生成 HTML 预览文件。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="dataJson">运行时 JSON 数据。</param>
    /// <param name="outputHtmlPath">输出 HTML 文件路径。</param>
    /// <param name="options">渲染选项。</param>
    public void RenderPreviewHtml(string templateContent, string? dataJson, string outputHtmlPath, NativeRenderOptions? options = null)
    {
        EnsureNotDisposed();
        ThrowIfFailed(_renderPreviewHtml(templateContent, dataJson, outputHtmlPath, NativeOptionsJsonContext.Serialize(options)));
    }

    /// <summary>
    /// 从模板和 JSON 数据生成 PDF 文件。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="dataJson">运行时 JSON 数据。</param>
    /// <param name="outputPdfPath">输出 PDF 文件路径。</param>
    /// <param name="options">渲染选项。</param>
    public void ExportPdf(string templateContent, string? dataJson, string outputPdfPath, NativeRenderOptions? options = null)
    {
        EnsureNotDisposed();
        ThrowIfFailed(_exportPdf(templateContent, dataJson, outputPdfPath, NativeOptionsJsonContext.Serialize(options)));
    }

    /// <summary>
    /// 获取当前线程最近一次 Native 错误消息。
    /// </summary>
    /// <returns>最近一次错误消息。没有错误时返回空字符串。</returns>
    public string GetLastError()
    {
        EnsureNotDisposed();
        return ReadWithGrowingBuffer(buffer => _lastError(buffer.Pointer, buffer.Size));
    }

    /// <summary>
    /// 释放已加载的 Native 动态库。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        NativeLibrary.Free(_handle);
        _disposed = true;
    }

    private static string ResolveDefaultLibraryName()
    {
        if (OperatingSystem.IsWindows())
        {
            return "ArtsReportPrint.dll";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "libArtsReportPrint.dylib";
        }

        return "libArtsReportPrint.so";
    }

    private TDelegate LoadDelegate<TDelegate>(string entryPoint)
        where TDelegate : Delegate
    {
        IntPtr pointer = NativeLibrary.GetExport(_handle, entryPoint);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(pointer);
    }

    private string ReadWithGrowingBuffer(Func<NativeBuffer, int> action)
    {
        int size = 4096;

        for (int attempt = 0; attempt < 4; attempt++)
        {
            using NativeBuffer buffer = NativeBuffer.Allocate(size);
            int result = action(buffer);

            if (result == NativeResultCode.Success)
            {
                return buffer.ReadString();
            }

            if (result != NativeResultCode.BufferTooSmall)
            {
                ThrowIfFailed(result);
            }

            size *= 2;
        }

        ThrowIfFailed(NativeResultCode.BufferTooSmall);
        return string.Empty;
    }

    private void ThrowIfFailed(int result)
    {
        if (result == NativeResultCode.Success)
        {
            return;
        }

        string message = GetLastError();
        if (string.IsNullOrWhiteSpace(message))
        {
            message = $"Native 调用失败，错误码：{result}。";
        }

        throw new NativeCallException(result, message);
    }

    private void EnsureNotDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaGetPrinters(IntPtr buffer, int bufferSize);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int FaPrintPdf(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pdfPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? printerName,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? optionsJson);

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
    private delegate int FaLastError(IntPtr buffer, int bufferSize);

    private sealed class NativeBuffer : IDisposable
    {
        private NativeBuffer(IntPtr pointer, int size)
        {
            Pointer = pointer;
            Size = size;
        }

        public IntPtr Pointer { get; }

        public int Size { get; }

        public static NativeBuffer Allocate(int size)
        {
            return new NativeBuffer(Marshal.AllocHGlobal(size), size);
        }

        public string ReadString()
        {
            return Marshal.PtrToStringUTF8(Pointer) ?? string.Empty;
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Pointer);
        }
    }
}
