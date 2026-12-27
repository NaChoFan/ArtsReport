using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Tables;

/// <summary>尚未完成绘制的边线样式也必须在编辑/转换时保留，不能以丢失声明换取成功。</summary>
public sealed class TableBorderStyleContractTests
{
    /// <summary>宽松FRX导入后，经JSON/XML/FRX重开仍保留通用和四边独立样式。</summary>
    [Theory]
    [InlineData("Dash", 0)] [InlineData("Dash", 1)] [InlineData("Dash", 2)]
    [InlineData("Dot", 0)] [InlineData("Dot", 1)] [InlineData("Dot", 2)]
    [InlineData("DashDot", 0)] [InlineData("DashDot", 1)] [InlineData("DashDot", 2)]
    [InlineData("DashDotDot", 0)] [InlineData("DashDotDot", 1)] [InlineData("DashDotDot", 2)]
    [InlineData("Double", 0)] [InlineData("Double", 1)] [InlineData("Double", 2)]
    [InlineData("Custom", 0)] [InlineData("Custom", 1)] [InlineData("Custom", 2)]
    public async Task StyleDeclarationSurvivesThreeFormats(string style, int format)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes($"""
            <Report><ReportPage Name="P"><DataBand Name="D" Height="37.8"><TableObject Name="T" Width="151.2" Height="37.8"><TableColumn Width="151.2"/><TableRow Height="37.8"><TableCell Name="C" Text="边框" Border.Lines="All" Border.Style="{style}" Border.LeftLine.Style="Solid" Border.RightLine.Style="Dot"/></TableRow></TableObject></DataBand></ReportPage></Report>
            """));
        FrxReportTemplateSerializer frx = new();
        var report = await frx.ReadAsync(input, new());
        IReportTemplateSerializer serializer = format switch
        {
            0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => frx,
        };
        using MemoryStream converted = new();
        await serializer.WriteAsync(report, converted, new()); converted.Position = 0;
        var reopened = await serializer.ReadAsync(converted, new());
        using MemoryStream output = new(); await frx.WriteAsync(reopened, output, new()); output.Position = 0;
        var cell = XDocument.Load(output).Descendants("TableCell").Single();
        Assert.Equal(style, (string?)cell.Attribute("Border.Style"));
        Assert.Equal("Solid", (string?)cell.Attribute("Border.LeftLine.Style"));
        Assert.Equal("Dot", (string?)cell.Attribute("Border.RightLine.Style"));
        Assert.Equal(style, (string?)cell.Attribute("Border.TopLine.Style"));
        Assert.Equal(style, (string?)cell.Attribute("Border.BottomLine.Style"));
    }

    /// <summary>产品部分覆盖保留null继承，显式Solid不被通用Dash覆盖，旧标记无Style仍可读取。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task PartialStyleOverrideKeepsInheritance(int format)
    {
        var report = Document(); var cell = Cell(report);
        cell.BorderStyle = ReportBorderStyle.Dash;
        cell.BorderSides = new() { Left = new() { Style = ReportBorderStyle.Solid } };
        IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        var reopened = Cell(await serializer.ReadAsync(saved, new()));
        Assert.Equal(ReportBorderStyle.Dash, reopened.BorderStyle);
        Assert.Equal(ReportBorderStyle.Solid, reopened.BorderSides!.Left!.Style);
        Assert.Null(reopened.BorderSides.Left.Color); Assert.Null(reopened.BorderSides.Left.Width);
        Assert.Null(reopened.BorderSides.Top); Assert.Null(reopened.BorderSides.Right); Assert.Null(reopened.BorderSides.Bottom);
        TableLayoutCell layout = new() { BorderStyle = reopened.BorderStyle, BorderSides = reopened.BorderSides };
        Assert.Equal(ReportBorderStyle.Solid, TableCellBorderResolver.Resolve(new(), layout, ReportBorderLines.Left).Style);
        Assert.Equal(ReportBorderStyle.Dash, TableCellBorderResolver.ResolveForDiagnostics(new(), layout, ReportBorderLines.Top).Style);
    }

    /// <summary>各绘制端按实际能力处理直接模型：HTML已消费共享点划线，其余未实现端及Custom仍明确拒绝。</summary>
    [Theory]
    [InlineData("html", ReportBorderStyle.DashDot)] [InlineData("xlsx", ReportBorderStyle.DashDot)] [InlineData("docx", ReportBorderStyle.DashDot)]
    [InlineData("html", ReportBorderStyle.Custom)] [InlineData("svg", ReportBorderStyle.Custom)] [InlineData("png", ReportBorderStyle.Custom)]
    [InlineData("pdf", ReportBorderStyle.Custom)] [InlineData("xlsx", ReportBorderStyle.Custom)] [InlineData("docx", ReportBorderStyle.Custom)]
    public async Task DirectModelCannotSilentlyRenderUnsupportedStyle(string format, ReportBorderStyle style)
    {
        var report = Document(); Cell(report).BorderStyle = style;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        IReportRenderer renderer = format switch
        {
            "svg" => new SvgReportExporter(), "png" => new PngReportExporter(), "pdf" => new PdfReportExporter(),
            "xlsx" => new XlsxReportExporter(), "docx" => new DocxReportExporter(), _ => new HtmlReportRenderer(),
        };
        if (format == "html" && style == ReportBorderStyle.DashDot)
        {
            string html = Encoding.UTF8.GetString((await renderer.RenderAsync(new() { LayoutDocument = layout })).Content);
            Assert.Contains("table-border-layer", html); Assert.Contains("stroke-dasharray=\"3 1 1 1\"", html);
            return;
        }
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => renderer.RenderAsync(new() { LayoutDocument = layout }));
        Assert.Contains("TABLE_BORDER_STYLE_UNSUPPORTED", error.Message);
    }

    /// <summary>枚举型整数、空值和未知名字都不能被宽松读取静默降级；错误保留属性位置。</summary>
    [Theory]
    [InlineData("99")] [InlineData("")] [InlineData("Solid, Dash")] [InlineData("dashed")]
    public async Task UnknownStyleIsAnExplicitParseFailure(string value)
    {
        string content = $"""<Report><ReportPage><DataBand><TableObject><TableRow><TableCell Name="C" Border.Style="{value}"/></TableRow></TableObject></DataBand></ReportPage></Report>""";
        using MemoryStream source = new(Encoding.UTF8.GetBytes(content));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(source, new()));
        Assert.Contains("FRX_TABLE_CELL_BORDER_INVALID", error.Message); Assert.Contains("@Border.Style", error.Message);
    }

    /// <summary>模型和分页副本隔离可变覆盖，诊断设计视图不伪造实线边框。</summary>
    [Fact]
    public async Task LayoutAndClonesKeepStyleWithoutChangingSource()
    {
        var report = Document(); var cell = Cell(report); cell.BorderStyle = ReportBorderStyle.Double;
        cell.BorderSides = new() { Left = new() { Style = ReportBorderStyle.Dot } };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var snapshot = ((TableLayoutContent)layout.Pages[0].Bands[0].Components[0].Content!).Rows[0].Cells[0];
        Assert.Equal(ReportBorderStyle.Double, snapshot.BorderStyle);
        Assert.Equal(ReportBorderStyle.Dot, snapshot.BorderSides!.Left!.Style);
        var clone = snapshot.CloneForPagination(); clone.BorderSides!.Left!.Style = ReportBorderStyle.Solid;
        Assert.Equal(ReportBorderStyle.Dot, snapshot.BorderSides.Left.Style);
        Assert.Equal(ReportBorderStyle.Dot, cell.BorderSides.Left!.Style);
        string css = DesignerComponentVisualBuilder.BuildTableCellStyle(cell);
        Assert.Contains("outline:2px dotted #b45309", css);
        Assert.DoesNotContain("px solid", css);
        Assert.Contains("不是打印效果", DesignerComponentVisualBuilder.GetTableCellBorderWarning(cell));
    }

    private static ReportDocument Document()
    {
        TableObject table = new()
        {
            Width = 40, Height = 10, Columns = [new() { Width = 40 }],
            Rows = [new() { Height = 10, Cells = [new() { Text = "边线", BorderLines = ReportBorderLines.All }] }],
        };
        ReportBand band = new() { Kind = ReportBandKind.Data, Height = 12, Components = [table] };
        return new() { Pages = [new() { Bands = [band] }] };
    }

    private static TableCell Cell(ReportDocument report) => ((TableObject)report.Pages[0].Bands[0].Components[0]).Rows[0].Cells[0];
}
