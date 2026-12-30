using System.Text;
using ArtsReport.Integration;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>预处理结果消费与状态回归；打印只注入假后端，绝不提交设备任务。</summary>
public sealed class ReportPreparedApiTests
{
    private const string Template = """
        {"name":"第一份报表","dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"name":"Page1","bands":[{"name":"Data","kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Name","width":120,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>未准备明确失败，不隐式访问源或向调用方流写入数据。</summary>
    [Fact]
    public async Task ExportRequiresPreparedResult()
    {
        using Report report = new(); using MemoryStream output = new();
        Assert.False(report.IsPrepared); Assert.Null(report.PreparedPages);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.ExportAsync(RenderFormat.Html, output));
        Assert.Equal(0, output.Length);
    }

    /// <summary>七种导出只消费同一准备结果，数据变更后不重查；普通Render仍显式准备最新数据。</summary>
    [Fact]
    public async Task PreparedExportsDoNotRequeryHostData()
    {
        using Report report = new(); await report.LoadFromStringAsync(Template);
        string current = "准备时商品"; int reads = 0;
        report.RegisterData("Items", new[] { 1 }, _ => { reads++; return new Dictionary<string, object?> { ["Name"] = current }; });
        var layout = await report.PrepareAsync();
        Assert.True(report.IsPrepared); Assert.Same(layout, report.PreparedPages); Assert.Equal(1, reads);
        current = "数据已变化";
        foreach (RenderFormat format in new[] { RenderFormat.Html, RenderFormat.Pdf, RenderFormat.Xlsx, RenderFormat.Docx, RenderFormat.Csv, RenderFormat.Svg, RenderFormat.Png })
        {
            using MemoryStream stream = new(); await report.ExportAsync(format, stream);
            Assert.True(stream.CanWrite); Assert.True(stream.Length > 0);
            if (format == RenderFormat.Html) { string html = Encoding.UTF8.GetString(stream.ToArray()); Assert.Contains("准备时商品", html); Assert.DoesNotContain("数据已变化", html); }
        }
        Assert.Equal(1, reads);
        string fresh = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Equal(2, reads); Assert.Contains("数据已变化", fresh);
    }

    /// <summary>加载新模板后可追加，绝对页码连续，但不修改调用方曾获得的旧页面包装。</summary>
    [Fact]
    public async Task AppendSurvivesTemplateLoadAndKeepsPreviousPages()
    {
        using Report report = new(); await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", """[{"Name":"第一批"}]""");
        var first = await report.PrepareAsync();
        await report.LoadFromStringAsync(Template.Replace("第一份报表", "第二份报表", StringComparison.Ordinal));
        report.RegisterJsonData("Items", """[{"Name":"第二批"}]""");
        var merged = await report.PrepareAsync(true);
        Assert.Equal(2, merged.Pages.Count); Assert.Equal(new[] { 1, 2 }, merged.Pages.Select(page => page.PageNumber));
        Assert.Equal(1, first.Pages[0].PageNumber); Assert.NotSame(first.Pages[0], merged.Pages[0]);
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.Contains("第一批", html); Assert.Contains("第二批", html);
        Assert.Contains("第一份报表", html); Assert.DoesNotContain("第二份报表", html);
    }

    /// <summary>追加和普通准备失败都清除可消费状态，防止错误后误导出上次单据。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPreparationCannotExportPreviousResult(bool append)
    {
        using Report report = new(); await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", """[{"Name":"旧结果"}]"""); await report.PrepareAsync();
        report.RegisterJsonData("Items", "bad");
        await Assert.ThrowsAnyAsync<Exception>(() => report.PrepareAsync(append));
        Assert.False(report.IsPrepared); Assert.Null(report.PreparedPages);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.RenderPreparedAsync(RenderFormat.Html));
    }

    /// <summary>取消准备同样失效旧结果，不因提前取消绕过失败状态处理。</summary>
    [Fact]
    public async Task CanceledPreparationClearsState()
    {
        using Report report = new(); await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", "[]"); await report.PrepareAsync();
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(true, canceled.Token));
        Assert.False(report.IsPrepared);
    }

    /// <summary>导出失败不覆盖旧文件，流从当前位置写且保持打开。</summary>
    [Fact]
    public async Task ExportHonorsFileAndStreamOwnership()
    {
        using Report report = new(); await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", """[{"Name":"已准备"}]"""); await report.PrepareAsync();
        using MemoryStream stream = new(); stream.WriteByte(42);
        await report.ExportAsync(RenderFormat.Html, stream); Assert.Equal(42, stream.ToArray()[0]); Assert.True(stream.CanWrite);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".html");
        await File.WriteAllTextAsync(path, "不可破坏旧文件");
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => report.ExportAsync((RenderFormat)999, path));
            Assert.Equal("不可破坏旧文件", await File.ReadAllTextAsync(path));
            await report.ExportAsync(RenderFormat.Html, path); Assert.Contains("已准备", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>跨页表格允许打印但禁止导出，预览专用文字不得进入打印作业。过滤后仍须保留原始预览。</summary>
    [Fact]
    public async Task PreparedPrintUsesPrintVisibilityAndPreservesPreview()
    {
        var printing = new LayoutPrintRecorder();
        using Report report = new(printing: printing);
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "conditional-output.frx"));
        var preview = await report.PrepareAsync();
        Assert.True((await report.PrintPreparedAsync()).Success);

        var pages = printing.SingleJob.Layout!.Pages;
        Assert.Equal(2, pages.Count);
        Assert.All(pages, page => Assert.Contains(page.Bands.SelectMany(band => band.Components), item => item.SourceName == "Items"));
        Assert.DoesNotContain(pages.SelectMany(page => page.Bands).SelectMany(band => band.Components), item => !item.Printable);
        Assert.Same(preview, report.PreparedPages);
        Assert.Contains(preview.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components), item => !item.Printable);
    }

    /// <summary>PrintPrepared 只传准备布局及原选项，不重新取数，保留后端拒绝结果。</summary>
    [Fact]
    public async Task PreparedPrintUsesOnlyInjectedBackend()
    {
        var printing = new LayoutPrintRecorder(rejectAt: 1);
        int reads = 0;
        using Report report = new(printing: printing); await report.LoadFromStringAsync(Template);
        report.RegisterData("Items", new[] { "商品" }, name => { reads++; return new Dictionary<string, object?> { ["Name"] = name }; });
        await report.PrepareAsync();
        PrintOptions options = new() { Copies = 2, Duplex = true };
        PrintResult result = await report.PrintPreparedAsync(options);
        Assert.False(result.Success); Assert.Equal("测试后端拒绝", result.Message); Assert.Equal(1, reads);
        Assert.Same(options, printing.SingleJob.Options);
        Assert.Equal("第一份报表", printing.SingleJob.Name);
        Assert.Contains("商品", printing.Text);
    }
}
