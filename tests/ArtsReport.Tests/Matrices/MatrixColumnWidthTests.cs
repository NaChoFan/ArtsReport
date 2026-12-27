using ArtsReport.Tests.Export.Word;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;
using ArtsReport.Export.Common;
using ArtsReport.Export.Word;
using ArtsReport.Rendering;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ArtsReport.Tests.Matrices;

/// <summary>动态Matrix列宽下限、实际总宽与模板往返回归。</summary>
public sealed class MatrixColumnWidthTests
{
    /// <summary>固定FRX直接导入和保存重开都生成九列250毫米宽，尺寸扩展单位不会被FRX像素转换二次缩放。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FixedFrxMinimumWidthsRemainMillimeters(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-matrix-column-width.frx"));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        LayoutComponent component = await Layout(report);
        Assert.Equal(250, component.Bounds.Width);
        Assert.Equal(9, Assert.IsType<TableLayoutContent>(component.Content).ColumnWidths.Count);
    }

    /// <summary>三种模板保留毫米扩展，动态明细/小计/总计均使用下限，标题列保持独立宽度。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task WidthsRoundTripAndGrowBeyondDesignWidth(TemplateFormat format)
    {
        ReportDocument report = Report(20, 30);
        Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]).HorizontalPagination = true;
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        report = await serializer.ReadAsync(saved, new());
        MatrixObject matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal(20, matrix.RowHeaderMinWidth);
        Assert.Equal(30, matrix.DataColumnMinWidth);
        Assert.True(matrix.HorizontalPagination);
        matrix.HorizontalPagination = false; // 此门禁单独测量完整未切片宽度；物理切片由专门回归验证。
        LayoutComponent component = await Layout(report);
        TableLayoutContent table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(9, table.ColumnWidths.Count); // 两标题列、四明细列、两小计列及一个总计列。
        Assert.Equal(new[] { 20d, 20, 30, 30, 30, 30, 30, 30, 30 }, table.ResolveColumnWidths(component.Bounds.Width));
        Assert.Equal(250, component.Bounds.Width);
        Assert.Equal(60, matrix.Width, 10); // FRX像素/毫米换算允许二进制舍入，布局不写回模板占位宽。
    }

    /// <summary>共享动态宽度到达HTML列组、SVG合并表头边线和原生Word九列网格，而不退回均分。</summary>
    [Fact]
    public async Task ExpandedWidthsReachNativeExportGeometry()
    {
        LayoutComponent component = await Layout(Report(20, 30));
        // 用宽纸检验导出几何；此测试不把宽纸替代横向分页或声称普通A4能完整打印宽表。
        RenderContext context = new() { LayoutDocument = new() { Pages = [new() { Width = 300, Height = 150, Bands = [new() { Components = [component] }] }] } };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "<col style=\"width:8%\">").Count);
        Assert.Equal(7, System.Text.RegularExpressions.Regex.Matches(html, "<col style=\"width:12%\">").Count);
        XDocument svg = XDocument.Parse(Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content));
        XElement[] edges = svg.Descendants().Where(element => (string?)element.Attribute("class") == "table-cell-border"
            && (string?)element.Attribute("y1") == (string?)element.Attribute("y2")).ToArray();
        double firstTop = edges.Min(edge => double.Parse((string)edge.Attribute("y1")!, CultureInfo.InvariantCulture));
        double[] widths = edges.Where(edge => double.Parse((string)edge.Attribute("y1")!, CultureInfo.InvariantCulture) == firstTop)
            .Select(edge => (double.Parse((string)edge.Attribute("x2")!, CultureInfo.InvariantCulture) - double.Parse((string)edge.Attribute("x1")!, CultureInfo.InvariantCulture)) * 25.4 / 96).ToArray();
        double[] expected = [20, 20, 60, 30, 60, 30, 30];
        Assert.Equal(expected.Length, widths.Length);
        for (int i = 0; i < widths.Length; i++) Assert.InRange(widths[i], expected[i] - .001, expected[i] + .001);
        var word = await new DocxReportExporter().RenderAsync(context);
        DocxExportTests.AssertValid(word.Content);
        using ZipArchive archive = new(new MemoryStream(word.Content), ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        double[] grid = XDocument.Load(xml).Descendants(w + "gridCol").Select(column => double.Parse((string)column.Attribute(w + "w")!, CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(9, grid.Length);
        Assert.All(grid.Take(2), value => Assert.InRange(value * 25.4 / 1440, 19.98, 20.02));
        Assert.All(grid.Skip(2), value => Assert.InRange(value * 25.4 / 1440, 29.98, 30.02));
    }

    /// <summary>零配置保留旧均分，单轴下限不能把另一轴挤小，低于设计均分的配置不会缩窄。</summary>
    [Theory]
    [InlineData(0, 0)] [InlineData(20, 0)] [InlineData(0, 30)] [InlineData(1, 1)]
    public async Task MinimumsNeverShrinkUnconfiguredColumns(double header, double data)
    {
        var component = await Layout(Report(header, data));
        var table = Assert.IsType<TableLayoutContent>(component.Content);
        double fallback = 60d / 9;
        var widths = table.ResolveColumnWidths(component.Bounds.Width);
        Assert.Equal(9, widths.Count);
        Assert.All(widths.Take(2), width => Assert.Equal(Math.Max(fallback, header), width, 8));
        Assert.All(widths.Skip(2), width => Assert.Equal(Math.Max(fallback, data), width, 8));
        if (header == 0 && data == 0) Assert.Empty(table.ColumnWidths);
        Assert.True(component.Bounds.Width >= 60);
    }

    /// <summary>非法下限在静态设计校验和实际布局都明确拒绝，不向输出端传入NaN/Infinity。</summary>
    [Theory]
    [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public async Task InvalidWidthsAreRejected(double invalid)
    {
        ReportDocument report = Report(invalid, invalid);
        var issues = new ReportTemplateValidator().Validate(report);
        Assert.Contains(issues, issue => issue.Code == "MATRIX_HEADER_WIDTH_INVALID");
        Assert.Contains(issues, issue => issue.Code == "MATRIX_DATA_WIDTH_INVALID");
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>有限单列下限累加溢出时也不能发布Infinity宽度。</summary>
    [Fact]
    public async Task WidthSumOverflowIsRejected()
    {
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(Report(double.MaxValue, double.MaxValue)));
    }

    private static ReportDocument Report(double header, double data) => new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components =
        [new MatrixObject { Width = 60, Height = 8, DataSourceName = "Rows", RowHeaderMinWidth = header, DataColumnMinWidth = data,
            RowDimensions = [new() { Expression = "[Fields.R]" }, new() { Expression = "[Fields.L]" }], ColumnDimensions = [new() { Expression = "[Fields.C]" }, new() { Expression = "[Fields.L]" }],
            ValueExpression = "[Fields.V]", ShowSubtotals = true, ShowColumnSubtotals = true }] }] }] };

    /// <summary>使用多个父组及两层标题，包含实际小计与总计生成列。</summary>
    private static async Task<LayoutComponent> Layout(ReportDocument report)
    {
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", Enumerable.Range(0, 4).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = index / 2, ["C"] = index / 2, ["L"] = index % 2, ["V"] = 1 }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        return Assert.Single(Assert.Single(layout.Pages).Bands).Components[0];
    }
}
