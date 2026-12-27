using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Core;
using ArtsReport.Scripting;
using ArtsReport.Data;
using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>固定 FRX 样本贯通导入、布局与 Office 导出，避免单模块测试掩盖组合错误。</summary>
public sealed class FrxOfficeExportTests
{
    /// <summary>真实SQLite查询结果贯通FRX往返、DataBand分页与Office导出，验证空结果及多页有序唯一数据。</summary>
    [Theory]
    [InlineData(0, false)] [InlineData(0, true)]
    [InlineData(3, false)] [InlineData(3, true)]
    [InlineData(25, false)] [InlineData(25, true)]
    public async Task SqliteFrxDataReachesPaginatedOfficeDocuments(int rowCount, bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-sqlite-runtime.frx"));
        FrxReportTemplateSerializer serializer = new();
        var report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        ReportDataResolveOptions options = new() { CreateDbConnection = _ => new SqliteConnection("Data Source=:memory:") };
        options.Parameters.Set("RowCount", rowCount);
        ReportExecutionContext execution = await new ReportDataService().ResolveAsync(report, options);
        Assert.Equal(rowCount, Assert.Single(execution.Tables).Rows.Count);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new() { ExecutionContext = context })
        });
        string[] codes = Enumerable.Range(1, rowCount).Select(index => "SQL-" + index.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        LayoutComponent[] components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(component => component.SourceName == "SqlRow").ToArray();
        Assert.Equal(codes.Select(code => code + " 真实数据库"), components.Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.NotEmpty(layout.Pages);
        if (rowCount == 25) Assert.True(layout.Pages.Count > 1, "较大真实SQL结果必须实际跨页。");
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        DocxExportTests.AssertValid(docx.Content);
        foreach (byte[] content in new[] { xlsx.Content, docx.Content })
        {
            string text = AssertContent(content, rowCount > 0 ? "真实数据库" : null, null);
            Assert.Equal(codes, Regex.Matches(text, "SQL-[0-9]{4}").Select(match => match.Value));
            if (rowCount == 0) Assert.DoesNotContain("真实数据库", text);
        }
        AssertPageStructure(xlsx.Content, layout.Pages.Count, true);
        AssertPageStructure(docx.Content, layout.Pages.Count, false);
    }

    /// <summary>固定FRX文本框样式经过导入、可选FRX往返、生产布局后仍保留原生Word背景、边框和旋转。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FrxTextBoxAppearanceReachesWordDocument(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-text-box-appearance.frx"));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new ReportSaveOptions());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new ReportLoadOptions());
        }
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        Assert.Single(layout.Pages);
        var expected = new[] {
            ("HorizontalEdges", "上下红框", "ABCDEF", "FF0000", 2d, ReportBorderLines.Top | ReportBorderLines.Bottom, 0d),
            ("VerticalEdges", "左右蓝框", "DDEEFF", "0000FF", 1.5d, ReportBorderLines.Left | ReportBorderLines.Right, 0d),
            ("RotatedFrame", "旋转全框", "FFEEDD", "008000", 1d, ReportBorderLines.All, 90d),
            ("TransparentText", "透明无框", (string?)null, (string?)null, 1d, ReportBorderLines.None, 0d) };
        LayoutComponent[] components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        Assert.Equal(4, components.Length);
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(result.Content);
        using MemoryStream output = new(result.Content);
        using ZipArchive archive = new(output, ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry("word/document.xml")!.Open();
        XDocument document = XDocument.Load(xml);
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XElement[] anchors = document.Descendants(wp + "anchor").ToArray();
        Assert.Equal(4, anchors.Length);
        foreach (var (name, text, background, borderColor, borderWidth, borders, angle) in expected)
        {
            LayoutComponent component = Assert.Single(components.Where(item => item.SourceName == name));
            Assert.Equal(borders, component.BorderLines);
            Assert.Equal(angle, Assert.IsType<TextLayoutContent>(component.Content).Angle);
            XElement anchor = Assert.Single(anchors.Where(item => (string?)item.Element(wp + "docPr")?.Attribute("name") == name));
            XElement appearance = Assert.Single(anchor.Descendants(wps + "spPr"));
            Assert.Equal(text, Assert.Single(anchor.Descendants(w + "t")).Value);
            Assert.Equal(background, (string?)appearance.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val"));
            if (background is null) Assert.NotNull(appearance.Element(a + "noFill"));
            XElement stroke = appearance.Element(a + "ln")!;
            if (borders == ReportBorderLines.None) Assert.NotNull(stroke.Element(a + "noFill"));
            else
            {
                Assert.Equal(borderColor, (string?)stroke.Element(a + "solidFill")?.Element(a + "srgbClr")?.Attribute("val"));
                Assert.Equal(Math.Round(borderWidth * .75 * 12700).ToString(System.Globalization.CultureInfo.InvariantCulture), (string?)stroke.Attribute("w"));
            }
            Assert.Equal(angle == 0 ? null : "5400000", (string?)appearance.Element(a + "xfrm")?.Attribute("rot"));
            if (borders is ReportBorderLines.None or ReportBorderLines.All)
                Assert.Equal("rect", (string?)appearance.Element(a + "prstGeom")?.Attribute("prst"));
            else Assert.Equal(3, appearance.Element(a + "custGeom")!.Element(a + "pathLst")!.Elements().Count());
        }
        Assert.Empty(archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
    }

    /// <summary>固定FRX的单元格边框、垂直对齐经生产解析和布局后仍须写入Word，不仅验证手工布局。</summary>
    [Fact]
    public async Task FrxTableCellStylesReachWordDocument()
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-table-cell-borders.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        LayoutComponent component = Assert.Single(layout.Pages.SelectMany(page => page.Bands)
            .SelectMany(band => band.Components).Where(item => item.SourceName == "StyledTable"));
        TableLayoutContent table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(ReportBorderLines.Top | ReportBorderLines.Bottom, table.Rows[0].Cells[0].BorderLines);
        Assert.Equal(ReportBorderLines.None, table.Rows[0].Cells[1].BorderLines);
        var result = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XElement[] cells = XDocument.Load(xml).Descendants(w + "tc").ToArray();
        Assert.Equal(3, cells.Length);
        Assert.All(cells, cell => Assert.Equal(4, Assert.Single(cell.Descendants(w + "tcBorders")).Elements().Count()));
        Assert.Equal(new[] { "上下红框", "无框居中", "继承蓝框" }, cells.Select(cell => string.Concat(cell.Descendants(w + "t").Select(text => text.Value))));
        Assert.Equal(new[] { "bottom", "center", "top" }, cells.Select(cell => (string?)cell.Element(w + "tcPr")?.Element(w + "vAlign")?.Attribute(w + "val")));
        XElement first = cells[0].Element(w + "tcPr")!.Element(w + "tcBorders")!;
        Assert.Equal("nil", (string?)first.Element(w + "left")?.Attribute(w + "val"));
        Assert.Equal("nil", (string?)first.Element(w + "right")?.Attribute(w + "val"));
        foreach (string side in new[] { "top", "bottom" })
        {
            Assert.Equal("single", (string?)first.Element(w + side)?.Attribute(w + "val"));
            Assert.Equal("FF0000", (string?)first.Element(w + side)?.Attribute(w + "color"));
            Assert.Equal("12", (string?)first.Element(w + side)?.Attribute(w + "sz"));
        }
        Assert.All(cells[1].Descendants(w + "tcBorders").Elements(), border => Assert.Equal("nil", (string?)border.Attribute(w + "val")));
        Assert.All(cells[2].Descendants(w + "tcBorders").Elements(), border =>
        {
            Assert.Equal("single", (string?)border.Attribute(w + "val"));
            Assert.Equal("0000FF", (string?)border.Attribute(w + "color"));
            Assert.Equal("9", (string?)border.Attribute(w + "sz"));
        });
    }

    /// <summary>分格 FRX 使用生产表达式求值器逐行绑定，Excel 和 Word 均保留每行字符及原有静态文本。</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(25)]
    public async Task CellularFrxBindsDataRowsThroughProductionEvaluator(int rowCount)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-cellular-text.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
        ReportExecutionContext execution = new();
        string[] codes = Enumerable.Range(1, rowCount).Select(index => "T" + index.ToString("D9", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        execution.SetTable(new ReportDataTable("Rows", codes.Select(code =>
            new ReportDataRow(new Dictionary<string, object?> { ["Code"] = code })).ToArray()));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new() { ExecutionContext = context })
        });
        LayoutComponent[] tickets = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(component => component.SourceName == "TicketCode").ToArray();
        Assert.Equal(codes, tickets.Select(component =>
            string.Concat(Assert.IsType<TextLayoutContent>(component.Content).Cells.Select(cell => cell.Text))));
        if (rowCount > 2) Assert.True(layout.Pages.Count > 1, "较大数据样本必须实际跨页，不能只检查单页成功。");
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        DocxExportTests.AssertValid(docx.Content);
        foreach (byte[] content in new[] { xlsx.Content, docx.Content })
        {
            string exportedText = AssertContent(content, "票据", null);
            int previous = -1;
            foreach (string code in codes)
            {
                int position = exportedText.IndexOf(code, StringComparison.Ordinal);
                Assert.True(position > previous, $"票据{code}缺失或输出顺序错误。");
                Assert.Equal(-1, exportedText.IndexOf(code, position + code.Length, StringComparison.Ordinal));
                previous = position;
            }
        }
        AssertPageStructure(xlsx.Content, layout.Pages.Count, true);
        AssertPageStructure(docx.Content, layout.Pages.Count, false);
    }

    /// <summary>每个布局页面在 Excel 对应工作表，在 Word 对应一个节，防止导出漏页。</summary>
    private static void AssertPageStructure(byte[] content, int pages, bool excel)
    {
        using MemoryStream stream = new(content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry(excel ? "xl/workbook.xml" : "word/document.xml")!.Open();
        XDocument document = XDocument.Load(xml);
        XName name = excel ? XName.Get("sheet", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")
            : XName.Get("sectPr", "http://schemas.openxmlformats.org/wordprocessingml/2006/main");
        Assert.Equal(pages, document.Descendants(name).Count());
    }

    /// <summary>无需外部数据库的样本必须生成非空布局，并保留关键文字或原生图形且通过整包校验。</summary>
    [Theory]
    [InlineData("advanced-richtext-rtf.frx", "Second", null)]
    [InlineData("advanced-table-columns.frx", "测试商品", null)]
    [InlineData("advanced-table-merged-header.frx", "销售汇总", null)]
    [InlineData("advanced-container-object.frx", "嵌套内容", null)]
    [InlineData("advanced-shape-object.frx", null, "geometry")]
    [InlineData("advanced-picture-effects.frx", null, "media")]
    public async Task FrxSampleProducesValidOfficeDocuments(string fileName, string? marker, string? nativeKind)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", fileName);
        await using FileStream input = File.OpenRead(path);
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions { ResolveSubreport = report.ResolveSubreport });
        Assert.NotEmpty(layout.Pages);
        Assert.NotEmpty(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        DocxExportTests.AssertValid(docx.Content);
        AssertContent(xlsx.Content, marker, nativeKind);
        AssertContent(docx.Content, marker, nativeKind);
    }

    /// <summary>结构有效但内容全丢也必须失败：跨单元格/Run拼接文字，并检查原生媒体或几何。</summary>
    private static string AssertContent(byte[] content, string? marker, string? nativeKind)
    {
        using MemoryStream stream = new(content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        List<XElement> elements = [];
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using Stream xml = entry.Open();
            elements.AddRange(XDocument.Load(xml).Descendants());
        }
        string text = string.Concat(elements.Where(element => element.Name.LocalName == "t"
                || element.Name == XName.Get("v", "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Select(element => element.Value));
        if (marker is not null) Assert.Contains(marker, text);
        if (nativeKind == "geometry")
            Assert.Contains(elements, element => element.Name.LocalName == "prstGeom" && element.Attribute("prst")?.Value == "triangle");
        if (nativeKind == "media")
            Assert.Contains(archive.Entries, entry => entry.FullName.Contains("/media/", StringComparison.Ordinal) && entry.Length > 0);
        return text;
    }
}
