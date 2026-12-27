using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Core;
using ArtsReport.Serialization;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Export.Pdf;
using ArtsReport.Designer.WebAssembly.State;
using System.IO.Compression;
using System.Xml.Linq;
using SkiaSharp;

namespace ArtsReport.Tests.Tables;

/// <summary>原生单格逐边实线颜色与宽度不可退化为组件统一边框。</summary>
public sealed class TableSideBorderTests
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-cell-side-borders.frx"));

    /// <summary>未指定的原生单边宽度默认1，而非继承Table的5；左右2/3、上下1必须在实际HTML中保留。</summary>
    [Fact]
    public async Task NativeSideWidthsAndColorsReachHtml()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source)); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains("border-left:2px solid #ff0000", html); Assert.Contains("border-top:1px solid #0000ff", html);
        Assert.Contains("border-right:3px solid #ff0000", html); Assert.Contains("border-bottom:1px solid #008000", html);
    }

    /// <summary>三格式重开后四边仍为独立参数，不被表的统一5px覆盖。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ThreeFormatsPreserveNativeEdges(int format)
    {
        var report = await Read(); IReportTemplateSerializer serializer = Serializer(format);
        using MemoryStream stream = new(); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        var reopened = await serializer.ReadAsync(stream, new()); var component = await Component(reopened);
        var cell = ((TableLayoutContent)component.Content!).Rows[0].Cells[0];
        Assert.Equal(new[] { 2d, 1, 3, 1 }, Sides.Select(line => TableCellBorderResolver.Resolve(component, cell, line).Width));
        Assert.Equal(new[] { "#ff0000", "#0000ff", "#ff0000", "#008000" }, Sides.Select(line => TableCellBorderResolver.Resolve(component, cell, line).Color.ToLowerInvariant()));
    }

    /// <summary>产品的部分覆盖必须保留null继承意图，而不是写回后变成四边硬编码。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task PartialOverrideKeepsNullInheritance(int format)
    {
        var report = await Read(); var source = Table(report).Rows[0].Cells[0];
        source.BorderWidth = 4; source.BorderSides = new() { Left = new() { Width = 2 } };
        using MemoryStream stream = new(); var serializer = Serializer(format); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        var reopened = await serializer.ReadAsync(stream, new()); var sides = Table(reopened).Rows[0].Cells[0].BorderSides!;
        Assert.Null(sides.Left!.Color); Assert.Null(sides.Top); Assert.Null(sides.Right); Assert.Null(sides.Bottom);
        var component = await Component(reopened); var cell = ((TableLayoutContent)component.Content!).Rows[0].Cells[0];
        Assert.Equal(4, TableCellBorderResolver.Resolve(component, cell, ReportBorderLines.Top).Width);
    }

    /// <summary>SVG的真实线节点分别携带线宽，不靠统一外框补边。</summary>
    [Fact]
    public async Task SvgContainsFourIndependentStrokes()
    {
        var layout = await new ReportLayoutEngine().LayoutAsync(await Read(), new());
        var output = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var lines = XDocument.Parse(Encoding.UTF8.GetString(output.Content)).Descendants().Where(node => (string?)node.Attribute("class") == "table-cell-border").ToArray();
        Assert.Equal(new[] { "2", "1", "3", "1" }, lines.Select(node => (string?)node.Attribute("stroke-width")));
    }

    /// <summary>生产PDF绘制入口的实际像素分别验证2/1/3/1px，且不改写源单格定义。</summary>
    [Fact]
    public async Task PdfProductionStrokesHaveIndependentThickness()
    {
        var report = await Read(); var component = await Component(report);
        // 放到画布内部，避免左/上边的半个笔画被位图原点裁掉，影响厚度测量。
        component.Bounds = new(10, 10, component.Bounds.Width, component.Bounds.Height);
        using SKBitmap bitmap = new(Pixel(component.Bounds.Right + 5), Pixel(component.Bounds.Bottom + 5));
        using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White); canvas.Scale(4);
        SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty); canvas.Flush();
        double x = component.Bounds.Left, y = component.Bounds.Top, right = component.Bounds.Right, bottom = component.Bounds.Bottom;
        foreach (var edge in new[] { (true, x, (y + bottom) / 2, 6), (false, (x + right) / 2, y, 3), (true, right, (y + bottom) / 2, 9), (false, (x + right) / 2, bottom, 3) })
        {
            int count = Enumerable.Range(-10, 21).Count(offset =>
            {
                var pixel = bitmap.GetPixel(Pixel(edge.Item2) + (edge.Item1 ? offset : 0), Pixel(edge.Item3) + (edge.Item1 ? 0 : offset));
                return pixel.Red < 100 || pixel.Green < 100 || pixel.Blue < 100;
            });
            Assert.InRange(count, edge.Item4 - 1, edge.Item4 + 1);
        }
        Assert.Equal(2, Table(report).Rows[0].Cells[0].BorderSides!.Left!.Width);
    }

    /// <summary>DOCX实际tcBorders按Word规定顺序及八分磅线宽生成，并通过完整包Schema。</summary>
    [Fact]
    public async Task DocxContainsIndependentNativeBorderSizes()
    {
        var output = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = await new ReportLayoutEngine().LayoutAsync(await Read(), new()) });
        DocxExportTests.AssertValid(output.Content); var xml = Entry(output.Content, "word/document.xml");
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var edges = xml.Descendants(w + "tcBorders").First().Elements().ToArray();
        Assert.Equal(new[] { "top", "left", "bottom", "right" }, edges.Select(node => node.Name.LocalName));
        Assert.Equal(new[] { "6", "12", "6", "18" }, edges.Select(node => (string?)node.Attribute(w + "sz")));
        Assert.Equal(new[] { "0000FF", "FF0000", "008000", "FF0000" }, edges.Select(node => ((string?)node.Attribute(w + "color"))!.ToUpperInvariant()));
    }

    /// <summary>XLSX原生单格border目录保留medium/thick/thin差异，而非仅Drawing快照有效。</summary>
    [Fact]
    public async Task XlsxNativeStylesHaveIndependentEdges()
    {
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = await new ReportLayoutEngine().LayoutAsync(await Read(), new()) });
        XlsxSchemaValidationTests.AssertValid(output.Content); AssertXlsxEdges(output.Content);
    }

    /// <summary>留白快照仅有一份正文及四个边线形状，不能叠加统一矩形覆盖四边。</summary>
    [Fact]
    public async Task XlsxPaddingOverlaySeparatesTextFromFourEdges()
    {
        var report = await Read(); Table(report).Rows[0].Cells[0].Padding = new() { Left = 1, Right = 1, Top = 1, Bottom = 1 };
        var output = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = await new ReportLayoutEngine().LayoutAsync(report, new()), FormatOptions = new XlsxExportOptions { CellPaddingMode = XlsxCellPaddingMode.DrawingOverlay } });
        XlsxSchemaValidationTests.AssertValid(output.Content); AssertXlsxEdges(output.Content);
        var drawing = Entry(output.Content, "xl/drawings/drawing1.xml");
        Assert.Equal(5, drawing.Root!.Elements().Count());
        Assert.Single(drawing.Descendants().Where(node => node.Name.LocalName == "t" && node.Value == "edges"));
    }

    /// <summary>隐藏某边优先于其覆盖值，显式None不能被逐边颜色重新开启。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(15)]
    public void SideOverridesCannotEnableMaskedBorders(int flags)
    {
        TableLayoutCell cell = new() { BorderLines = (ReportBorderLines)flags, BorderSides = new() { Left = new() { Width = 3 } } };
        foreach (var side in Sides) Assert.Equal(((ReportBorderLines)flags).HasFlag(side), TableCellBorderResolver.Resolve(new(), cell, side).Visible);
    }

    /// <summary>布局与分页副本的可变覆盖数据不能反向修改源模板或相邻分页副本。</summary>
    [Fact]
    public async Task LayoutAndPaginationCloneSideDefinitions()
    {
        var report = await Read(); var cell = ((TableLayoutContent)(await Component(report)).Content!).Rows[0].Cells[0];
        var copy = cell.CloneForPagination(); copy.BorderSides!.Left!.Width = 99;
        Assert.Equal(2, cell.BorderSides!.Left!.Width); cell.BorderSides.Left.Width = 50;
        Assert.Equal(2, Table(report).Rows[0].Cells[0].BorderSides!.Left!.Width);
    }

    /// <summary>非法编辑不产生撤销；成功提交克隆调用方参数，撤销重做使用独立快照。</summary>
    [Fact]
    public async Task DesignerSideEditsAreValidatedAndUndoable()
    {
        DesignerState state = new(); var report = await Read(); var table = Table(report); var cell = table.Rows[0].Cells[0];
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableCellBorderSide(table, cell, ReportBorderLines.Left, new() { Width = -1 }); Assert.False(state.CanUndo);
        ReportBorderSide value = new() { Width = 7, Color = "#123456" };
        state.UpdateTableCellBorderSide(table, cell, ReportBorderLines.Left, value); value.Width = 99; Assert.Equal(7, cell.BorderSides!.Left!.Width);
        await state.UndoAsync(); Assert.Equal(2, ((TableObject)state.SelectedComponent!).Rows[0].Cells[0].BorderSides!.Left!.Width);
        await state.RedoAsync(); Assert.Equal(7, ((TableObject)state.SelectedComponent!).Rows[0].Cells[0].BorderSides!.Left!.Width);
    }

    /// <summary>新覆盖字段严格拒绝非有限线宽与非法/透明颜色。</summary>
    [Theory]
    [InlineData(-1, "#123456")] [InlineData(double.NaN, "#123456")] [InlineData(double.PositiveInfinity, "#123456")]
    [InlineData(1, "red")] [InlineData(1, "#00112233")] [InlineData(1, "#nothex")]
    public void InvalidSideValuesAreNotSilentlyNormalized(double width, string color)
        => Assert.NotNull(new ReportBorderSide { Width = width, Color = color }.GetValidationError());

    /// <summary>坏FRX参数必须带对象路径与行位置拒绝，不能默认为1px/黑色。</summary>
    [Theory]
    [InlineData("Width", "oops")] [InlineData("Width", "NaN")] [InlineData("Width", "-1")]
    [InlineData("Color", "NotAColor")] [InlineData("Color", "Transparent")] [InlineData("Color", "#gggggg")]
    public async Task MalformedNativeSideParametersHaveLocatedErrors(string field, string value)
    {
        var document = XDocument.Parse(Source); document.Descendants("TableCell").Single().SetAttributeValue("Border.LeftLine." + field, value);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(document.ToString()));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
        Assert.Contains("FRX_TABLE_CELL_BORDER_INVALID", error.Message); Assert.Contains("TableObject[Edges]", error.Message); Assert.Contains("行", error.Message);
    }

    /// <summary>后匹配的统一条件颜色/宽度应覆盖旧逐边值，源定义仍保持原样。</summary>
    [Fact]
    public async Task ConditionalUniformBorderReplacesSideOverridesWithoutMutatingSource()
    {
        var report = await Read(); var source = Table(report).Rows[0].Cells[0];
        source.ConditionalFormats.Add(new() { Condition = "true", BorderWidth = 4, BorderColor = "#123456" });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (_, _) => true });
        var component = layout.Pages[0].Bands[0].Components[0]; var cell = ((TableLayoutContent)component.Content!).Rows[0].Cells[0];
        foreach (var line in Sides) { var edge = TableCellBorderResolver.Resolve(component, cell, line); Assert.Equal(4, edge.Width); Assert.Equal("#123456", edge.Color); }
        Assert.Equal(2, source.BorderSides!.Left!.Width); Assert.Equal("#0000ff", source.BorderSides.Top!.Color, ignoreCase: true);
    }

    /// <summary>命名样式继承暂未支持原生写出时明确拒绝；JSON/XML仍可保存，而非输出错误的四边。</summary>
    [Fact]
    public async Task NamedParentInheritanceHasExplicitFrxWriteBoundary()
    {
        var report = await Read(); Table(report).StyleName = "NamedParent"; var cell = Table(report).Rows[0].Cells[0];
        cell.BorderColor = null; cell.BorderWidth = null; cell.BorderSides = new() { Left = new() { Width = 2 } };
        using MemoryStream output = new(); var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().WriteAsync(report, output, new()));
        Assert.Contains("命名", error.Message);
        foreach (int format in new[] { 0, 1 }) { using MemoryStream buffer = new(); await Serializer(format).WriteAsync(report, buffer, new()); Assert.True(buffer.Length > 0); }
        Assert.Null(cell.BorderSides.Top);
    }

    /// <summary>完整原样本不改字节；四个具有原生不同线宽的格均成功建模。</summary>
    [Fact]
    public async Task OfficialFourCellsKeepLeftRightTwoAndTopBottomOne()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-official-table.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var cells = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>().SelectMany(table => table.Rows).SelectMany(row => row.Cells.Concat(row.CoveredCells.Select(covered => covered.Cell))).Where(cell => new[] { "Cell28", "Cell30", "Cell32", "Cell34" }.Contains(cell.Name)).ToArray();
        Assert.Equal(4, cells.Length);
        foreach (var cell in cells) Assert.Equal(new[] { 2d, 1, 2, 1 }, Sides.Select(side => cell.BorderSides!.GetSide(side)!.Width!.Value));
    }

    /// <summary>非实线及未知的嵌套参数仍拒绝严格导入，不以颜色/宽度新支持为由误放行。</summary>
    [Theory]
    [InlineData("Border.LeftLine.Style", "Dash")] [InlineData("Border.LeftLine.Style", "Double")]
    [InlineData("Border.LeftLine.Unknown.Color", "Red")]
    public async Task RemainingNativeBorderCapabilitiesStayExplicit(string attribute, string value)
    {
        var document = XDocument.Parse(Source); document.Descendants("TableCell").Single().SetAttributeValue(attribute, value);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(document.ToString()));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
        Assert.Contains("FRX_TABLE_CELL_BORDER_UNSUPPORTED", error.Message);
    }

    /// <summary>PNG输出像素使用四边颜色；采样远离正文及角点，不能用统一红框代替。</summary>
    [Fact]
    public async Task PngContainsIndependentEdgeColors()
    {
        var layout = await new ReportLayoutEngine().LayoutAsync(await Read(), new()); var component = layout.Pages[0].Bands[0].Components[0];
        component.Bounds = new(10, 10, component.Bounds.Width, component.Bounds.Height);
        var output = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout }); using var bitmap = SKBitmap.Decode(output.Content);
        var bounds = component.Bounds; double midX = (bounds.Left + bounds.Right) / 2, midY = (bounds.Top + bounds.Bottom) / 2;
        foreach (var point in new[] { (bounds.Left, midY, SKColors.Red), (midX, bounds.Top, SKColors.Blue), (bounds.Right, midY, SKColors.Red), (midX, bounds.Bottom, SKColors.Green) })
        {
            var actual = bitmap.GetPixel((int)Math.Round(point.Item1 * 96 / 25.4), (int)Math.Round(point.Item2 * 96 / 25.4));
            // 1px线的抗锯齿覆盖受像素中心影响，比较主通道而非要求边缘恰好完全不透明。
            Assert.True(Math.Abs(actual.Red - point.Item3.Red) < 140 && Math.Abs(actual.Green - point.Item3.Green) < 140 && Math.Abs(actual.Blue - point.Item3.Blue) < 140, $"实际{actual}，期望{point.Item3}");
        }
    }

    /// <summary>设计画布CSS按缩放生成四边线宽；此门禁不冒充浏览器实际交互验收。</summary>
    [Theory]
    [InlineData(.5, "1", "1.5")] [InlineData(1.5, "3", "4.5")]
    public async Task DesignerCssScalesEachBorderIndependently(double zoom, string left, string right)
    {
        var report = await Read(); var css = DesignerComponentVisualBuilder.BuildTableCellStyle(Table(report).Rows[0].Cells[0], zoom);
        Assert.Contains($"border-left:{left}px solid #ff0000", css); Assert.Contains($"border-right:{right}px solid #ff0000", css);
    }

    private static readonly ReportBorderLines[] Sides = [ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom];
    private static int Pixel(double value) => (int)Math.Round(value * 72 / 25.4 * 4);
    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static async Task<ReportDocument> Read() { using MemoryStream input = new(Encoding.UTF8.GetBytes(Source)); return await new FrxReportTemplateSerializer().ReadAsync(input, new()); }
    private static async Task<LayoutComponent> Component(ReportDocument report) => Assert.Single((await new ReportLayoutEngine().LayoutAsync(report, new())).Pages[0].Bands[0].Components);
    private static IReportTemplateSerializer Serializer(int format) => format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
    private static XDocument Entry(byte[] content, string name) { using ZipArchive archive = new(new MemoryStream(content)); using var stream = archive.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static void AssertXlsxEdges(byte[] content)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var sheet = Entry(content, "xl/worksheets/sheet1.xml"); var styles = Entry(content, "xl/styles.xml");
        var cell = sheet.Descendants(s + "c").First(node => node.Descendants(s + "t").Any(text => text.Value == "edges"));
        int styleIndex = (int)cell.Attribute("s")!; int borderIndex = (int)styles.Root!.Element(s + "cellXfs")!.Elements().ElementAt(styleIndex).Attribute("borderId")!;
        var border = styles.Root.Element(s + "borders")!.Elements().ElementAt(borderIndex);
        Assert.Equal(new[] { "medium", "thin", "thick", "thin" }, new[] { "left", "top", "right", "bottom" }.Select(side => (string?)border.Element(s + side)!.Attribute("style")));
        Assert.Equal(new[] { "FFFF0000", "FF0000FF", "FFFF0000", "FF008000" }, new[] { "left", "top", "right", "bottom" }.Select(side => ((string?)border.Element(s + side)!.Element(s + "color")!.Attribute("rgb"))!.ToUpperInvariant()));
    }
}
