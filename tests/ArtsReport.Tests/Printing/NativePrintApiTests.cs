using ArtsReport.Tests.Fixtures;
using System.Runtime.InteropServices;
using System.Text;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Native;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Printing;

/// <summary>
/// 包含 Native C ABI 托管入口测试。
/// </summary>
public sealed class NativePrintApiTests
{
    /// <summary>只准备原生打印任务，验证独立参数、选项、模板和系统默认的优先级，以及打印条件与数据求值。</summary>
    /// <param name="explicitPrinter">独立的打印机参数。</param>
    /// <param name="optionsPrinter">选项 JSON 中的打印机。</param>
    /// <param name="templatePrinter">报表默认打印机。</param>
    /// <param name="expected">期望队列，空值由平台选择系统默认。</param>
    [Theory]
    [InlineData("指定", "选项", "模板", "指定")]
    [InlineData("", "选项", "模板", "选项")]
    [InlineData("", " ", "模板", "模板")]
    [InlineData("", "", null, null)]
    public async Task NativeReportPrintUsesFilteredLayout(string explicitPrinter, string optionsPrinter, string? templatePrinter, string? expected)
    {
        var report = ReportTestFactory.CreateInvoiceReport();
        report.DefaultPrinterName = templatePrinter;
        report.Pages[0].Bands[0].Components[0].Exportable = false;
        report.Pages[0].Bands[^1].Components[0].Printable = false;
        await using var stream = new MemoryStream();
        await new ReportTemplateService().SaveAsync(stream, "native.artsreport.json", report);
        using var template = NativeString.FromString(Encoding.UTF8.GetString(stream.ToArray()));
        using var data = NativeString.FromString("[{\"Name\":\"原生条目\",\"Quantity\":3}]");
        using var printer = NativeString.FromString(explicitPrinter);
        using var options = NativeString.FromString($$$"""
            {"templateFileName":"native.artsreport.json","dataSourceName":"Items","printerName":"{{{optionsPrinter}}}",
             "copies":2,"parameters":{"Title":"本次打印标题"}}
            """);
        var recorder = new Integration.LayoutPrintRecorder();
        Assert.True(NativePrintApi.PrintReportCore(template.Pointer, data.Pointer,
            printer.Pointer, options.Pointer, recorder).Success);
        var job = recorder.SingleJob;
        Assert.Equal(PrintJobContentKind.Layout, job.ContentKind);
        Assert.Empty(job.FilePath);
        Assert.Equal(report.Name, job.Name);
        Assert.Equal(2, job.Options.Copies);
        Assert.Equal(expected, job.Options.PrinterName);
        var page = Assert.Single(Assert.IsType<ReportLayoutDocument>(job.Layout).Pages);
        var components = page.Bands.SelectMany(band => band.Components).ToList();
        Assert.Contains(components, c => c.Content is TextLayoutContent { Text: "本次打印标题" });
        Assert.Contains(components, c => c.Content is TextLayoutContent { Text: "原生条目" });
        Assert.DoesNotContain(components, c => c.SourceName == "FooterText");
    }

    /// <summary>运行参数从Native选项进入统一编排，未提供时继续使用模板默认值。</summary>
    [Theory]
    [InlineData("{\"templateFileName\":\"native.artsreport.json\",\"parameters\":{\"Title\":\"业务系统传入标题\"}}", "业务系统传入标题")]
    [InlineData("{\"TemplateFileName\":\"native.artsreport.json\",\"Parameters\":null}", "销售明细")]
    public async Task NativeRuntimeParametersReachPreview(string optionsJson, string expected)
    {
        string path = Path.Combine(Path.GetTempPath(), $"native-parameters-{Guid.NewGuid():N}.html");
        try
        {
            using NativeString template = NativeString.FromString(await CreateTemplateAsync());
            using NativeString data = NativeString.FromString("[]");
            using NativeString output = NativeString.FromString(path);
            using NativeString options = NativeString.FromString(optionsJson);
            Assert.Equal(NativeResultCode.Success, NativePrintApi.RenderPreviewHtmlForManaged(template.Pointer, data.Pointer, output.Pointer, options.Pointer));
            Assert.Contains(expected, File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
    }

    /// <summary>SDK约定的camelCase格式选项必须生效，FRX不能误按默认JSON解释。</summary>
    [Fact]
    public void NativeOptionsHonorCamelCaseTemplateFormat()
    {
        string path = Path.Combine(Path.GetTempPath(), $"native-frx-{Guid.NewGuid():N}.html");
        try
        {
            using NativeString template = NativeString.FromString("<Report><ReportPage Name=\"P\"><ReportTitleBand Name=\"Title\" Height=\"37.8\"><TextObject Name=\"V\" Width=\"378\" Height=\"37.8\" Text=\"原生FRX选项\"/></ReportTitleBand></ReportPage></Report>");
            using NativeString output = NativeString.FromString(path);
            using NativeString options = NativeString.FromString("{\"templateFileName\":\"native.frx\"}");
            Assert.Equal(NativeResultCode.Success, NativePrintApi.RenderPreviewHtmlForManaged(template.Pointer, IntPtr.Zero, output.Pointer, options.Pointer));
            Assert.Contains("原生FRX选项", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
    }

    /// <summary>小写copies不允许被忽略；只调用离线入口，绝不提交系统任务。</summary>
    [Fact]
    public void NativeOptionsHonorCamelCaseCopiesValidation()
    {
        string path = Path.GetTempFileName();
        try
        {
            using NativeString file = NativeString.FromString(path);
            using NativeString options = NativeString.FromString("{\"copies\":0}");
            using NativeBuffer error = NativeBuffer.Allocate(2048);
            Assert.Equal(NativeResultCode.OperationFailed, NativePrintApi.PrintPdfForManaged(file.Pointer, IntPtr.Zero, options.Pointer));
            Assert.Equal(NativeResultCode.Success, NativePrintApi.LastErrorMessageForManaged(error.Pointer, error.Size));
            Assert.Contains("打印份数必须大于 0", error.ReadString(), StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
    }

    /// <summary>类型初始化失败必须保留实际依赖错误，而不只返回没有诊断价值的外层消息。</summary>
    [Fact]
    public void NativeErrorPreservesInitializerCauseWithoutStackTrace()
    {
        using NativeBuffer buffer = NativeBuffer.Allocate(2048);
        int result = NativePrintApi.Execute(() => throw new TypeInitializationException("NativeRendering", new DllNotFoundException("缺少测试依赖（未加载设备）")));
        Assert.Equal(NativeResultCode.OperationFailed, result);
        Assert.Equal(NativeResultCode.Success, NativePrintApi.LastErrorMessageForManaged(buffer.Pointer, buffer.Size));
        Assert.Contains("缺少测试依赖", buffer.ReadString(), StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", buffer.ReadString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证 Native 打印机查询会写入 JSON 缓冲区。
    /// </summary>
    [Fact]
    public void NativeApiCanWritePrintersJson()
    {
        using NativeBuffer buffer = NativeBuffer.Allocate(512);

        int result = NativePrintApi.GetPrintersForManaged(buffer.Pointer, buffer.Size);

        Assert.Equal(NativeResultCode.Success, result);
        Assert.Equal("[]", buffer.ReadString());
    }

    /// <summary>
    /// 验证缓冲区不足时返回稳定错误码。
    /// </summary>
    [Fact]
    public void NativeApiReportsSmallBuffer()
    {
        using NativeBuffer buffer = NativeBuffer.Allocate(2);

        int result = NativePrintApi.GetPrintersForManaged(buffer.Pointer, buffer.Size);

        Assert.Equal(NativeResultCode.BufferTooSmall, result);
    }

    /// <summary>
    /// 验证 Native 最近错误接口可以返回中文错误。
    /// </summary>
    [Fact]
    public void NativeApiCanReadLastError()
    {
        using NativeBuffer buffer = NativeBuffer.Allocate(256);

        int result = NativePrintApi.PrintPdfForManaged(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        int errorResult = NativePrintApi.LastErrorMessageForManaged(buffer.Pointer, buffer.Size);

        Assert.Equal(NativeResultCode.InvalidArgument, result);
        Assert.Equal(NativeResultCode.Success, errorResult);
        Assert.Contains("PDF 文件路径不能为空", buffer.ReadString(), StringComparison.Ordinal);
    }

    /// <summary>离线入口即使接收存在的文件也不能冒充已提交；错误经C ABI返回码和详情传回。</summary>
    [Fact]
    public void OfflineNativePrintCannotReturnSuccessfulSubmission()
    {
        string path = Path.GetTempFileName();
        try
        {
            using NativeString file = NativeString.FromString(path);
            using NativeBuffer buffer = NativeBuffer.Allocate(2048);

            int result = NativePrintApi.PrintPdfForManaged(file.Pointer, IntPtr.Zero, IntPtr.Zero);
            int errorResult = NativePrintApi.LastErrorMessageForManaged(buffer.Pointer, buffer.Size);

            Assert.Equal(NativeResultCode.OperationFailed, result);
            Assert.Equal(NativeResultCode.Success, errorResult);
            Assert.Contains("未调用系统打印 API", buffer.ReadString(), StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// 验证 Native HTML 预览可以写入输出文件。
    /// </summary>
    [Fact]
    public async Task NativeApiCanRenderPreviewHtmlFile()
    {
        string outputPath = Path.Combine(Path.GetTempPath(), $"artsreport-preview-{Guid.NewGuid():N}.html");

        try
        {
            string template = await CreateTemplateAsync();
            using NativeString templatePointer = NativeString.FromString(template);
            using NativeString dataPointer = NativeString.FromString("[{\"Name\":\"Native商品\",\"Quantity\":2}]");
            using NativeString outputPointer = NativeString.FromString(outputPath);
            using NativeString optionsPointer = NativeString.FromString("{\"templateFileName\":\"native.artsreport.json\",\"dataSourceName\":\"Items\"}");

            int result = NativePrintApi.RenderPreviewHtmlForManaged(templatePointer.Pointer, dataPointer.Pointer, outputPointer.Pointer, optionsPointer.Pointer);

            Assert.Equal(NativeResultCode.Success, result);
            Assert.Contains("Native商品", File.ReadAllText(outputPath), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(outputPath);
        }
    }

    /// <summary>
    /// 验证 Native PDF 导出可以写入输出文件。
    /// </summary>
    [Fact]
    public async Task NativeApiCanExportPdfFile()
    {
        string outputPath = Path.Combine(Path.GetTempPath(), $"artsreport-{Guid.NewGuid():N}.pdf");

        try
        {
            string template = await CreateTemplateAsync();
            using NativeString templatePointer = NativeString.FromString(template);
            using NativeString dataPointer = NativeString.FromString("[{\"Name\":\"Native商品\",\"Quantity\":2}]");
            using NativeString outputPointer = NativeString.FromString(outputPath);
            using NativeString optionsPointer = NativeString.FromString("{\"templateFileName\":\"native.artsreport.json\",\"dataSourceName\":\"Items\"}");

            int result = NativePrintApi.ExportPdfForManaged(templatePointer.Pointer, dataPointer.Pointer, outputPointer.Pointer, optionsPointer.Pointer);

            Assert.Equal(NativeResultCode.Success, result);
            byte[] bytes = File.ReadAllBytes(outputPath);
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(outputPath);
        }
    }

    private static async Task<string> CreateTemplateAsync()
    {
        await using MemoryStream stream = new();
        await new ReportTemplateService().SaveAsync(stream, "native.artsreport.json", ReportTestFactory.CreateInvoiceReport());
        return Encoding.UTF8.GetString(stream.ToArray());
    }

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

    private sealed class NativeString : IDisposable
    {
        private NativeString(IntPtr pointer)
        {
            Pointer = pointer;
        }

        public IntPtr Pointer { get; }

        public static NativeString FromString(string value)
        {
            return new NativeString(Marshal.StringToCoTaskMemUTF8(value));
        }

        public void Dispose()
        {
            Marshal.FreeCoTaskMem(Pointer);
        }
    }
}
