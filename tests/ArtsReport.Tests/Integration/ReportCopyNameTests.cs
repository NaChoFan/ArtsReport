using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Printing.Core;

namespace ArtsReport.Tests.Integration;

/// <summary>使用内存捕获服务核对预览名和逐联打印，不连接系统打印队列。</summary>
public sealed class ReportCopyNameTests
{
    private const string Template = """
        <Report PrintSettings.CopyNames="预览&#13;&#10;第一联&#13;&#10;第二联&#13;&#10;其余联">
          <ReportPage><ReportTitleBand Height="37.8">
            <TextObject Name="Copy" Width="151.2" Height="37.8" Text="[CopyName#]"/>
          </ReportTitleBand></ReportPage>
        </Report>
        """;

    /// <summary>静默任务按单次覆盖、模板默认、系统默认的顺序选择，传入的选项可安全复用。</summary>
    [Fact]
    public async Task DirectPrintRespectsCodeAndTemplateDefaultsWithoutChangingTheCaller()
    {
        var printer = new LayoutPrintRecorder();
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template.Replace("<Report ", "<Report PrintSettings.Printer=\"模板队列\" "));
        Assert.Equal("模板队列", report.DefaultPrinterName);
        await report.PrintAsync();
        var options = new PrintOptions { PrinterName = "本次队列" };
        await report.PrintAsync(options);
        Assert.Equal("模板队列", report.DefaultPrinterName);
        report.DefaultPrinterName = "代码默认";
        await report.PrintAsync();
        report.DefaultPrinterName = "  ";
        await report.PrintAsync();
        Assert.Equal(new string?[] { "模板队列", "本次队列", "代码默认", null }, printer.Jobs.Select(job => job.Options.PrinterName));
    }

    /// <summary>已准备报表和预览按首批设备提交。改动模板不影响已准备页面，各联保留其他打印选项。</summary>
    [Fact]
    public async Task PreparedPrintingUsesFrozenDefaultForPreviewAndAllCopies()
    {
        var printer = new LayoutPrintRecorder();
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template);
        report.DefaultPrinterName = "准备时的队列";
        var layout = await report.PrepareAsync();
        report.DefaultPrinterName = "新的队列";
        var options = new PrintOptions { Copies = 2, PageRange = "1", Duplex = true, PaperName = "A4", Orientation = PrintOrientation.Landscape };
        await report.PrintPreparedAsync(options);
        Assert.Null(options.PrinterName);
        Assert.Equal(2, options.Copies);
        Assert.Equal(2, printer.Jobs.Count);
        Assert.All(printer.Jobs.Select(item => item.Options), job =>
        {
            Assert.Equal("准备时的队列", job.PrinterName);
            Assert.Equal(1, job.Copies);
            Assert.True(job.Duplex);
            Assert.Equal("1", job.PageRange);
            Assert.Equal("A4", job.PaperName);
            Assert.Equal(PrintOrientation.Landscape, job.Orientation);
        });
        await report.PrintPreviewAsync(layout, CancellationToken.None);
        Assert.Equal("准备时的队列", printer.Jobs[2].Options.PrinterName);
        Assert.Equal("第一联", Label(printer.Jobs[2].Layout!));
        await report.PrintPreparedAsync(new PrintOptions { PrinterName = "单次队列" });
        Assert.Equal("单次队列", printer.Jobs[3].Options.PrinterName);
    }

    /// <summary>验证原生换行往返、首行预览和实际份号选择。视图重复过滤后不得覆盖已选定的副本。</summary>
    [Fact]
    public async Task PreviewAndPrintShareFrozenNames()
    {
        var serializer = new FrxReportTemplateSerializer();
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Template));
        var model = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        using MemoryStream saved = new();
        await serializer.WriteAsync(model, saved, new());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new());
        Assert.Equal(model.PrintCopyNames, reopened.PrintCopyNames);
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new());
        reopened.PrintCopyNames = "新名称";
        Assert.Equal("预览", Label(layout));
        Assert.Equal("第一联", Label(layout.ForOutput(RenderPurpose.Print)));
        var second = new LayoutOutputFilter(RenderPurpose.Print, default) { CopyIndex = 2 }.Select(layout);
        Assert.Equal("第二联", Label(second.ForOutput(RenderPurpose.Print)));
        Assert.Equal("其余联", Label(new LayoutOutputFilter(RenderPurpose.Print, default) { CopyIndex = 6 }.Select(layout)));
        Assert.Equal("预览", Label(layout.ForOutput(RenderPurpose.Export)));
    }

    /// <summary>同一准备快照按份输出独立布局，保持调用方配置不变，遇到拒绝立即停止。</summary>
    /// <param name="reject">需要拒绝的份号，零表示全部接受。</param>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task NamedCopiesSubmitOncePerCopyAndStopOnFailure(int reject)
    {
        var printer = new LayoutPrintRecorder(reject);
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template);
        var layout = await report.PrepareAsync();
        report.Document.PrintCopyNames = null;
        PrintOptions options = new() { Copies = 4, Duplex = true, PageRange = "1", PrinterName = "隔离测试" };
        var result = await report.PrintPreparedAsync(options);
        Assert.Equal(reject == 0, result.Success);
        Assert.Contains("隔离测试", result.Message);
        Assert.Contains($"已提交 {(reject == 0 ? 4 : 1)} 份", result.Message);
        if (reject > 0)
        {
            Assert.Contains("第 2 份被拒绝", result.Message);
            Assert.Contains("另有 2 份未尝试", result.Message);
            Assert.Contains("测试后端拒绝", result.Message);
        }
        Assert.Equal(reject == 0 ? 4 : reject, printer.Jobs.Count);
        string[] labels = ["第一联", "第二联", "其余联", "其余联"];
        Assert.Equal(labels.Take(printer.Jobs.Count), printer.Jobs.Select(job => Label(job.Layout!)));
        Assert.Equal(4, options.Copies);
        Assert.All(printer.Jobs.Select(item => item.Options), job =>
        {
            Assert.NotSame(options, job);
            Assert.Equal(1, job.Copies);
            Assert.Equal(options.PageRange, job.PageRange);
            Assert.Equal(options.PrinterName, job.PrinterName);
            Assert.True(job.Duplex);
        });
        Assert.Equal("预览", Label(layout));
    }

    /// <summary>三联全部受理时回执汇总整批数量，保留后台针对每一份给出的作业编号。</summary>
    /// <returns>使用内存打印服务核验三次提交及整批回执的任务。</returns>
    [Fact]
    public async Task ThreeNamedCopiesReportTotalAndAllJobReferences()
    {
        var options = new PrintOptions { Copies = 3, PrinterName = "原队列" };
        var printer = new LayoutPrintRecorder
        {
            OnSubmit = index =>
            {
                // 模拟界面在等待第一份回执时重用选项切换下一批队列。
                options.PrinterName = "下一批队列";
                return new PrintResult(true, $"队列单号 JOB-{index}");
            }
        };
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template);
        var result = await report.PrintAsync(options);
        Assert.True(result.Success);
        Assert.Equal(3, printer.Jobs.Count);
        Assert.All(printer.Jobs, job => Assert.Equal("原队列", job.Options.PrinterName));
        Assert.Contains("原队列", result.Message);
        Assert.Contains("已提交 3 份", result.Message);
        for (int index = 1; index <= 3; index++) Assert.Contains($"JOB-{index}", result.Message);
    }

    /// <summary>提交期间超时或取消，保留原始异常和已提交事实，不能把进行中的联次误报为已拒绝。</summary>
    /// <param name="cancel">为真时模拟队列在第二联提交期间抛出带令牌的取消异常。</param>
    /// <returns>核对未重试、未继续下一份和异常链的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedCopiesPreservePartialReceiptWhenBackendThrows(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        Exception original = cancel ? new OperationCanceledException("后端取消", cancellation.Token) : new TimeoutException("后端超时");
        var printer = new LayoutPrintRecorder
        {
            OnSubmit = index => index == 2 ? throw original : new PrintResult(true, "已接收 JOB-1")
        };
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template);
        var operation = report.PrintAsync(new PrintOptions { Copies = 3, PrinterName = "测试队列" }, cancellation.Token);
        Exception error = cancel
            ? await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation)
            : await Assert.ThrowsAsync<PrintException>(() => operation);
        if (cancel) Assert.Equal(cancellation.Token, ((OperationCanceledException)error).CancellationToken);
        Assert.Same(original, error.InnerException);
        Assert.Contains(original.Message, error.Message);
        Assert.Contains("测试队列", error.Message);
        Assert.Contains("已提交 1 份", error.Message);
        Assert.Contains("JOB-1", error.Message);
        Assert.Contains("第 2 份提交状态未知", error.Message);
        Assert.Contains("另有 1 份未尝试", error.Message);
        Assert.Equal(2, printer.Jobs.Count);
    }

    /// <summary>第一份已确认后、第二份交给后台之前取消，剩余两份均未尝试。</summary>
    /// <returns>核对取消令牌、已确认份数和未尝试份数的任务。</returns>
    [Fact]
    public async Task CancellationBetweenCopiesDoesNotReportAnUnknownSubmission()
    {
        using var cancellation = new CancellationTokenSource();
        var printer = new LayoutPrintRecorder
        {
            OnSubmit = _ =>
            {
                cancellation.Cancel();
                return new PrintResult(true, "已接收");
            }
        };
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            report.PrintAsync(new PrintOptions { Copies = 3 }, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Contains("已提交 1 份", error.Message);
        Assert.Contains("另有 2 份未尝试", error.Message);
        Assert.DoesNotContain("状态未知", error.Message);
        Assert.Single(printer.Jobs);
    }

    /// <summary>没有联名的多份报表和只打印一份的联名报表仍原样返回单个驱动作业的回执。</summary>
    /// <param name="copies">驱动接收的份数，多份测试时模板移除联名引用。</param>
    /// <returns>核对回执身份和驱动份数的任务。</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task SingleJobPreservesBackendResult(int copies)
    {
        var receipt = new PrintResult(true, "单一作业");
        var printer = new LayoutPrintRecorder { OnSubmit = _ => receipt };
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(copies == 1 ? Template : Template.Replace("[CopyName#]", "普通文本"));
        var result = await report.PrintAsync(new PrintOptions { Copies = copies });
        Assert.Same(receipt, result);
        Assert.Equal(copies, Assert.Single(printer.Jobs).Options.Copies);
    }

    /// <summary>读取本夹具唯一的普通文本组件，核对实际联次。</summary>
    /// <param name="layout">原准备布局或按用途生成的只读视图。</param>
    /// <returns>当前布局实际显示的名称。</returns>
    private static string Label(ReportLayoutDocument layout) =>
        Assert.IsType<TextLayoutContent>(layout.Pages.Single().Bands.Single().Components.Single().Content).Text;
}
