using System.Text;
using ArtsReport.Integration;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>报表门面的无浏览器数据、预览、打印与窗口分派回归。</summary>
public sealed class ReportFacadeTests
{
    private const string Template = """
        {"name":"门面测试","parameters":[{"name":"Caption","defaultValue":"默认标题"}],"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"name":"Page1","bands":[{"name":"Title","kind":"ReportTitle","height":15,"components":[{"$type":"text","name":"Caption","width":180,"height":10,"expression":"[Parameters.Caption]"}]},{"name":"Data","kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Name","width":180,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>注册参数和对象生效，单页位图及边界错误均无需窗口。</summary>
    [Fact]
    public async Task NativePreviewUsesRegisteredDataAndChecksPageBounds()
    {
        using Report report = new();
        await report.LoadContentAsync(Template, "test.json");
        report.SetParameter("Caption", "原生标题");
        report.RegisterData("Items", new[] { "原生商品" }, name => new Dictionary<string, object?> { ["Name"] = name });
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("原生标题", html); Assert.Contains("原生商品", html);
        var layout = await report.PrepareAsync();
        byte[] png = await report.RenderPageAsync(layout, 0);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png.Take(8));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.RenderPageAsync(layout, -1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.RenderPageAsync(layout, layout.Pages.Count));
    }

    /// <summary>非法新模板不覆盖已加载文档，替换成功后保留宿主绑定。</summary>
    [Fact]
    public async Task TemplateReplacementIsTransactionalAndPreservesBindings()
    {
        using Report report = new();
        await report.LoadContentAsync(Template, "test.json");
        var original = report.Document;
        await Assert.ThrowsAnyAsync<Exception>(() => report.LoadContentAsync("bad", "test.json"));
        Assert.Same(original, report.Document);
        report.SetParameter("Caption", "保留参数");
        report.RegisterData("Items", new[] { "保留数据" }, name => new Dictionary<string, object?> { ["Name"] = name });
        string xml = await report.SaveContentAsync("test.xml");
        await report.LoadContentAsync(xml, "test.xml");
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("保留参数", html); Assert.Contains("保留数据", html);
    }

    /// <summary>打印传入真实PDF和原始选项，保留失败结果，不执行系统副作用。</summary>
    [Fact]
    public async Task PrintPassesPdfAndPreservesBackendFailure()
    {
        CapturingPrinter printer = new();
        string path;
        using (Report report = new(printing: printer))
        {
            await report.LoadContentAsync(Template, "test.json");
            report.RegisterData("Items", Array.Empty<string>(), name => new Dictionary<string, object?> { ["Name"] = name });
            PrintOptions options = new() { PrinterName = "验收队列", Copies = 2, PageRange = "1", Duplex = true };
            PrintResult result = await report.Print(options);
            Assert.False(result.Success); Assert.Equal("测试后端拒绝", result.Message);
            Assert.Same(options, printer.Job!.Options);
            path = printer.Job.FilePath; Assert.True(File.Exists(path));
        }
        Assert.False(File.Exists(path));
    }

    /// <summary>未设置窗口适配器明确失败，Show/Design只委托各自入口。</summary>
    [Fact]
    public async Task WindowCallsAreExplicitAndDisposedReportRejectsOperations()
    {
        Report report = new();
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.Show());
        FakeWindows windows = new(); report.Windows = windows;
        await report.Show(); await report.Design();
        Assert.Equal(1, windows.PreviewCount); Assert.Equal(1, windows.DesignCount);
        report.Dispose();
        Assert.Throws<ObjectDisposedException>(() => report.SetParameter("x", 1));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.Show());
    }

    private sealed class CapturingPrinter : IPrintService
    {
        internal PrintJob? Job { get; private set; }
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PrinterInfo>>([]);
        public async Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
        {
            byte[] bytes = await File.ReadAllBytesAsync(job.FilePath, cancellationToken);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            Job = job; return new PrintResult(false, "测试后端拒绝");
        }
    }
    private sealed class FakeWindows : IReportWindowService
    {
        internal int PreviewCount { get; private set; }
        internal int DesignCount { get; private set; }
        public Task ShowAsync(Report report, CancellationToken cancellationToken = default) { PreviewCount++; return Task.CompletedTask; }
        public Task DesignAsync(Report report, CancellationToken cancellationToken = default) { DesignCount++; return Task.CompletedTask; }
    }
}
