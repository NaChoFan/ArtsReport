using System.Runtime.InteropServices;
using System.Text.Json;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;
using ArtsReport.Server;

namespace ArtsReport.Printing.Native;

/// <summary>
/// 提供面向 C ABI 的 Native 导出入口。
/// </summary>
public static class NativePrintApi
{
    private static readonly AsyncLocal<string?> LastError = new();

    /// <summary>
    /// 获取打印机列表 JSON。
    /// </summary>
    /// <param name="buffer">输出缓冲区。</param>
    /// <param name="bufferSize">输出缓冲区大小。</param>
    /// <returns>操作返回码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "fa_get_printers")]
    public static int GetPrinters(IntPtr buffer, int bufferSize)
    {
        return GetPrintersCore(buffer, bufferSize, true);
    }

    /// <summary>
    /// 获取打印机列表 JSON 的离线托管测试入口；不访问系统设备，返回空列表，不等同于原生真实枚举验收。
    /// </summary>
    /// <param name="buffer">输出缓冲区。</param>
    /// <param name="bufferSize">输出缓冲区大小。</param>
    /// <returns>操作返回码。</returns>
    public static int GetPrintersForManaged(IntPtr buffer, int bufferSize)
    {
        return GetPrintersCore(buffer, bufferSize, false);
    }

    private static int GetPrintersCore(IntPtr buffer, int bufferSize, bool systemDiscovery)
    {
        return Execute(() =>
        {
            PlatformPrintService service = new(new PlatformPrintServiceOptions
            {
                EnableSystemPrinting = false,
                EnableSystemPrinterDiscovery = systemDiscovery,
            });

            IReadOnlyList<PrinterInfo> printers = service.GetPrintersAsync().GetAwaiter().GetResult();
            string json = JsonSerializer.Serialize(printers.ToArray(), NativeJsonSerializerContext.Default.PrinterInfoArray);
            return WriteOutput(json, buffer, bufferSize);
        });
    }

    /// <summary>
    /// 提交 PDF 打印任务。
    /// </summary>
    /// <param name="pdfPath">PDF 文件路径。</param>
    /// <param name="printerName">打印机名称。为空时使用默认打印机。</param>
    /// <param name="optionsJson">打印选项 JSON。</param>
    /// <returns>操作返回码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "fa_print_pdf")]
    public static int PrintPdf(IntPtr pdfPath, IntPtr printerName, IntPtr optionsJson)
    {
        return PrintPdfCore(pdfPath, printerName, optionsJson, true);
    }

    /// <summary>
    /// PDF打印的离线托管测试入口；强制关闭系统打印，不会提交任务，也不能返回提交成功。
    /// </summary>
    /// <param name="pdfPath">PDF 文件路径。</param>
    /// <param name="printerName">打印机名称。</param>
    /// <param name="optionsJson">打印选项 JSON。</param>
    /// <returns>操作返回码。</returns>
    public static int PrintPdfForManaged(IntPtr pdfPath, IntPtr printerName, IntPtr optionsJson)
    {
        return PrintPdfCore(pdfPath, printerName, optionsJson, false);
    }

    private static int PrintPdfCore(IntPtr pdfPath, IntPtr printerName, IntPtr optionsJson, bool systemPrinting)
    {
        return Execute(() =>
        {
            string filePath = RequireString(pdfPath, "PDF 文件路径不能为空。");
            PrintOptions options = ReadPrintOptions(optionsJson);
            string? requestedPrinterName = NativeUtf8String.Read(printerName);

            if (!string.IsNullOrWhiteSpace(requestedPrinterName))
            {
                options.PrinterName = requestedPrinterName;
            }

            PlatformPrintService service = new(new PlatformPrintServiceOptions
            {
                EnableSystemPrinting = systemPrinting,
                EnableSystemPrinterDiscovery = false,
            });

            PrintResult result = service.PrintAsync(new PrintJob
            {
                Name = "ArtsReport Native PDF Print",
                FilePath = filePath,
                ContentKind = PrintJobContentKind.Pdf,
                Options = options,
            }).GetAwaiter().GetResult();

            if (!result.Success) throw new PrintException(result.Message);
            return NativeResultCode.Success;
        });
    }

    /// <summary>
    /// 从模板和运行时 JSON 数据生成 HTML 预览文件。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="dataJson">运行时 JSON 数据。</param>
    /// <param name="outputPath">HTML 输出文件路径。</param>
    /// <param name="optionsJson">渲染选项 JSON。</param>
    /// <returns>操作返回码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "fa_render_preview_html")]
    public static int RenderPreviewHtml(IntPtr templateContent, IntPtr dataJson, IntPtr outputPath, IntPtr optionsJson)
    {
        return RenderPreviewHtmlCore(templateContent, dataJson, outputPath, optionsJson);
    }

    /// <summary>
    /// 生成 HTML 预览文件的托管测试入口。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="dataJson">运行时 JSON 数据。</param>
    /// <param name="outputPath">输出文件路径。</param>
    /// <param name="optionsJson">渲染选项 JSON。</param>
    /// <returns>操作返回码。</returns>
    public static int RenderPreviewHtmlForManaged(IntPtr templateContent, IntPtr dataJson, IntPtr outputPath, IntPtr optionsJson)
    {
        return RenderPreviewHtmlCore(templateContent, dataJson, outputPath, optionsJson);
    }

    private static int RenderPreviewHtmlCore(IntPtr templateContent, IntPtr dataJson, IntPtr outputPath, IntPtr optionsJson)
    {
        return Execute(() =>
        {
            string outputFile = RequireString(outputPath, "HTML 输出文件路径不能为空。");
            NativeRenderingDependencies.EnsureLoaded();
            ServerReportRenderRequest request = CreateRenderRequest(templateContent, dataJson, optionsJson);
            ServerReportRenderResult result = new ServerReportRenderService().RenderHtmlAsync(request).GetAwaiter().GetResult();
            WriteFile(outputFile, result.Content);
            return NativeResultCode.Success;
        });
    }

    /// <summary>
    /// 从模板和运行时 JSON 数据生成 PDF 文件。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="dataJson">运行时 JSON 数据。</param>
    /// <param name="outputPath">PDF 输出文件路径。</param>
    /// <param name="optionsJson">渲染选项 JSON。</param>
    /// <returns>操作返回码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "fa_export_pdf")]
    public static int ExportPdf(IntPtr templateContent, IntPtr dataJson, IntPtr outputPath, IntPtr optionsJson)
    {
        return ExportPdfCore(templateContent, dataJson, outputPath, optionsJson);
    }

    /// <summary>
    /// 生成 PDF 文件的托管测试入口。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="dataJson">运行时 JSON 数据。</param>
    /// <param name="outputPath">输出文件路径。</param>
    /// <param name="optionsJson">渲染选项 JSON。</param>
    /// <returns>操作返回码。</returns>
    public static int ExportPdfForManaged(IntPtr templateContent, IntPtr dataJson, IntPtr outputPath, IntPtr optionsJson)
    {
        return ExportPdfCore(templateContent, dataJson, outputPath, optionsJson);
    }

    private static int ExportPdfCore(IntPtr templateContent, IntPtr dataJson, IntPtr outputPath, IntPtr optionsJson)
    {
        return Execute(() =>
        {
            string outputFile = RequireString(outputPath, "PDF 输出文件路径不能为空。");
            NativeRenderingDependencies.EnsureLoaded();
            ServerReportRenderRequest request = CreateRenderRequest(templateContent, dataJson, optionsJson);
            ServerReportRenderResult result = new ServerReportRenderService().ExportPdfAsync(request).GetAwaiter().GetResult();
            WriteFile(outputFile, result.Content);
            return NativeResultCode.Success;
        });
    }

    /// <summary>
    /// 获取最近一次 Native 调用错误信息。
    /// </summary>
    /// <param name="buffer">输出缓冲区。</param>
    /// <param name="bufferSize">输出缓冲区大小。</param>
    /// <returns>操作返回码。</returns>
    [UnmanagedCallersOnly(EntryPoint = "fa_last_error")]
    public static int LastErrorMessage(IntPtr buffer, int bufferSize)
    {
        return LastErrorMessageForManaged(buffer, bufferSize);
    }

    /// <summary>
    /// 获取最近一次错误信息的托管测试入口。
    /// </summary>
    /// <param name="buffer">输出缓冲区。</param>
    /// <param name="bufferSize">输出缓冲区大小。</param>
    /// <returns>操作返回码。</returns>
    public static int LastErrorMessageForManaged(IntPtr buffer, int bufferSize)
    {
        string message = LastError.Value ?? string.Empty;
        return NativeUtf8String.TryWrite(message, buffer, bufferSize)
            ? NativeResultCode.Success
            : NativeResultCode.BufferTooSmall;
    }

    /// <summary>
    /// 执行托管 Native 操作，并把异常转换为稳定错误码。
    /// </summary>
    /// <param name="operation">操作函数。</param>
    /// <returns>操作返回码。</returns>
    public static int Execute(Func<int> operation)
    {
        try
        {
            LastError.Value = null;
            return operation();
        }
        catch (ArgumentException exception)
        {
            LastError.Value = exception.Message;
            return NativeResultCode.InvalidArgument;
        }
        catch (Exception exception)
        {
            // 原生库没有托管异常栈可供调用方展开；保留最内层原因，避免类型初始化错误掩盖缺失依赖。
            Exception cause = exception.GetBaseException();
            LastError.Value = ReferenceEquals(cause, exception) ? exception.Message : $"{exception.Message} 原始错误：{cause.Message}";
            return NativeResultCode.OperationFailed;
        }
    }

    /// <summary>
    /// 写入最近一次错误信息，供测试和托管适配层使用。
    /// </summary>
    /// <param name="message">错误信息。</param>
    public static void SetLastErrorForTesting(string message)
    {
        LastError.Value = message;
    }

    private static int WriteOutput(string value, IntPtr buffer, int bufferSize)
    {
        return NativeUtf8String.TryWrite(value, buffer, bufferSize)
            ? NativeResultCode.Success
            : NativeResultCode.BufferTooSmall;
    }

    private static string RequireString(IntPtr pointer, string message)
    {
        string? value = NativeUtf8String.Read(pointer);

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(message);
        }

        return value;
    }

    private static PrintOptions ReadPrintOptions(IntPtr optionsJson)
    {
        string? json = NativeUtf8String.Read(optionsJson);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new PrintOptions();
        }

        return JsonSerializer.Deserialize(json, NativeJsonSerializerContext.Default.PrintOptions)
            ?? throw new ArgumentException("打印选项 JSON 内容为空。");
    }

    private static ServerReportRenderRequest CreateRenderRequest(IntPtr templateContent, IntPtr dataJson, IntPtr optionsJson)
    {
        string template = RequireString(templateContent, "模板内容不能为空。");
        NativeRenderOptions options = ReadRenderOptions(optionsJson);

        return new ServerReportRenderRequest
        {
            TemplateContent = template,
            TemplateFileName = options.TemplateFileName,
            DataJson = NativeUtf8String.Read(dataJson),
            DataSourceName = options.DataSourceName,
            Parameters = options.Parameters ?? new(StringComparer.OrdinalIgnoreCase),
        };
    }

    private static NativeRenderOptions ReadRenderOptions(IntPtr optionsJson)
    {
        string? json = NativeUtf8String.Read(optionsJson);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new NativeRenderOptions();
        }

        return JsonSerializer.Deserialize(json, NativeJsonSerializerContext.Default.NativeRenderOptions)
            ?? throw new ArgumentException("渲染选项 JSON 内容为空。");
    }

    private static void WriteFile(string outputFile, byte[] content)
    {
        string? directory = Path.GetDirectoryName(outputFile);

        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(outputFile, content);
    }
}
