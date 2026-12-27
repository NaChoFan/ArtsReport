using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Server;
using ArtsReport.Integration;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>通用单格Border.Style与逐边样式适用同一能力边界，不能静默降级成实线。</summary>
public sealed class FrxTableUniformBorderStyleTests
{
    /// <summary>严格导入必须拒绝尚未贯通输出端的通用边线样式。</summary>
    [Theory]
    [InlineData("Dash")]
    [InlineData("Dot")]
    [InlineData("DashDot")]
    [InlineData("DashDotDot")]
    [InlineData("Double")]
    [InlineData("Custom")]
    public async Task StrictImportDoesNotAcceptUniformNonSolidStyle(string style)
    {
        using MemoryStream stream = Source(style);
        ReportTemplateSerializationException error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true }));
        Assert.Contains("FRX_TABLE_CELL_BORDER_UNSUPPORTED", error.Message);
    }

    /// <summary>宽松导入允许检查模板，但必须报告有损项，不能以成功返回代表样式已支持。</summary>
    [Theory]
    [InlineData("Dash")]
    [InlineData("Dot")]
    [InlineData("DashDot")]
    [InlineData("DashDotDot")]
    [InlineData("Double")]
    [InlineData("Custom")]
    public async Task PermissiveImportReportsUniformNonSolidStyle(string style)
    {
        ReportLoadOptions options = new();
        using MemoryStream stream = Source(style);
        await new FrxReportTemplateSerializer().ReadAsync(stream, options);
        Assert.Contains(options.Diagnostics, diagnostic => diagnostic.Code == "FRX_TABLE_CELL_BORDER_UNSUPPORTED");
    }

    /// <summary>显式Solid与未声明样式的旧模板保持可导入，不误扩大拒绝范围。</summary>
    [Theory]
    [InlineData("Solid")]
    [InlineData("solid")]
    public async Task SolidRemainsSupported(string style)
    {
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        using MemoryStream stream = Source(style);
        await new FrxReportTemplateSerializer().ReadAsync(stream, options);
        Assert.DoesNotContain(options.Diagnostics, diagnostic => diagnostic.Code == "FRX_TABLE_CELL_BORDER_UNSUPPORTED");
    }

    /// <summary>生产渲染入口不能丢弃导入诊断后返回看似成功的错误样式或静态设计行。</summary>
    [Theory]
    [InlineData("html", false)] [InlineData("pdf", false)] [InlineData("xlsx", false)] [InlineData("csv", false)]
    [InlineData("html", true)] [InlineData("pdf", true)] [InlineData("xlsx", true)] [InlineData("csv", true)]
    public async Task RuntimeExportRejectsKnownLossyFrx(string format, bool manualBuild)
    {
        using MemoryStream source = Source(manualBuild ? "Solid" : "Dash");
        string content = Encoding.UTF8.GetString(source.ToArray());
        if (manualBuild) content = content.Replace("<TableObject Name=", "<TableObject ManualBuildEvent=\"BuildRows\" Name=", StringComparison.Ordinal);
        ServerReportRenderRequest request = new() { TemplateContent = content, TemplateFileName = "lossy.frx" };
        ServerReportRenderService service = new();
        ServerReportException error = await Assert.ThrowsAsync<ServerReportException>(() => format switch
        {
            "pdf" => service.ExportPdfAsync(request), "xlsx" => service.ExportXlsxAsync(request),
            "csv" => service.ExportCsvAsync(request), _ => service.RenderHtmlAsync(request),
        });
        Assert.Equal("REPORT_TEMPLATE_INVALID", error.Code);
        Assert.Contains(manualBuild ? "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED" : "FRX_TABLE_CELL_BORDER_UNSUPPORTED", error.Message);
    }

    /// <summary>业务门面同样拒绝有损FRX，失败时保留已经加载的可用模板。</summary>
    [Fact]
    public async Task FacadeRejectsLossyFrxWithoutReplacingDocument()
    {
        using Report report = new();
        await report.LoadContentAsync("""{"name":"保留模板","pages":[{"bands":[]}]}""", "valid.json");
        var original = report.Document;
        using MemoryStream source = Source("Dash");
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadContentAsync(Encoding.UTF8.GetString(source.ToArray()), "lossy.frx"));
        Assert.Same(original, report.Document);
    }

    /// <summary>文件路径入口与内存入口采用同一严格运行策略。</summary>
    [Fact]
    public async Task FileRuntimeEntrypointsRejectPersistedLossyFixture()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-native-cell-uniform-border.frx");
        ServerReportException error = await Assert.ThrowsAsync<ServerReportException>(() =>
            new ServerReportRenderService().RenderHtmlAsync(new() { TemplatePath = path }));
        Assert.Equal("REPORT_TEMPLATE_INVALID", error.Code);
        using Report report = new();
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadAsync(path));
        Assert.Throws<InvalidOperationException>(() => report.Document);
    }

    /// <summary>诊断能定位原始单元格行列，但不携带单据正文。</summary>
    [Fact]
    public async Task DiagnosticHasSourceLocationWithoutCellText()
    {
        using MemoryStream stream = Source("Dash");
        ReportLoadOptions options = new();
        await new FrxReportTemplateSerializer().ReadAsync(stream, options);
        var diagnostic = Assert.Single(options.Diagnostics.Where(item => item.Code == "FRX_TABLE_CELL_BORDER_UNSUPPORTED"));
        Assert.Contains("Table1", diagnostic.Path); Assert.Contains("Cell1", diagnostic.Path);
        Assert.True(diagnostic.Line > 0); Assert.True(diagnostic.Column > 0);
        Assert.DoesNotContain("正文", diagnostic.Message);
    }

    private static MemoryStream Source(string style) => new(Encoding.UTF8.GetBytes($"""
        <Report><ReportPage Name="Page1"><DataBand Name="Data1" Height="37.8"><TableObject Name="Table1" Width="151.2" Height="37.8"><TableColumn Width="151.2"/><TableRow Height="37.8"><TableCell Name="Cell1" Text="正文" Border.Lines="All" Border.Style="{style}"/></TableRow></TableObject></DataBand></ReportPage></Report>
        """));
}
