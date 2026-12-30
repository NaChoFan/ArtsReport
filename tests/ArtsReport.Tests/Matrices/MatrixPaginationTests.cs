using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Rendering;
using System.IO.Compression;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证动态交叉表按实际行数分页，完整多级表头重复且聚合原值不丢失。</summary>
public sealed class MatrixPaginationTests
{
    /// <summary>两层/三层表头必须作为完整块重复，明细和总计各输出一次，过期设计高度不能压缩所有数据。</summary>
    [Theory]
    [InlineData(2)] [InlineData(3)]
    public async Task DynamicMatrixRepeatsWholeHierarchyAndKeepsNumericMetadata(int levels)
    {
        MatrixObject matrix = new() { Name = "LongMatrix", Width = 100, Height = 8, DataSourceName = "Rows",
            RowExpression = "[Fields.Row]", ValueExpression = "[Fields.Amount]", ValueFormat = "0.0%", ExcelNumberFormat = "0.0%" };
        matrix.ColumnDimensions = Enumerable.Range(0, levels).Select(index => new MatrixDimensionDefinition { Expression = "[Fields.C" + index + "]" }).ToList();
        var layout = await BuildAsync(matrix, 20);
        Assert.True(layout.Pages.Count > 1, "实际行高超过页面时必须分页，不能挤在8毫米设计高度中。");
        var tables = layout.Pages.Select(page => Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands
            .SelectMany(band => band.Components).Where(component => component.SourceName == "LongMatrix")).Content)).ToArray();
        string[][] firstHeaders = tables[0].Rows.Take(levels).Select(row => row.Cells.Select(cell => cell.Text).ToArray()).ToArray();
        foreach (var table in tables)
        {
            Assert.Equal(levels, table.HeaderRowCount);
            Assert.True(table.Rows.Count > levels, "不能输出只有重复表头没有明细的空分页段。");
            for (int index = 0; index < levels; index++) Assert.Equal(firstHeaders[index], table.Rows[index].Cells.Select(cell => cell.Text));
        }
        var details = tables.SelectMany(table => table.Rows.Skip(levels)).ToArray();
        Assert.Equal(Enumerable.Range(1, 20).Select(index => "R" + index.ToString("D2")).Append("合计"), details.Select(row => row.Cells[0].Text));
        Assert.Equal(2.5, details[^1].Cells[1].NumericValue);
        Assert.All(details.Take(20), row => { Assert.Equal(.125, row.Cells[1].NumericValue); Assert.Equal("0.0%", row.Cells[1].FormatString); });
        foreach (var page in layout.Pages)
        {
            var footer = Assert.Single(page.Bands.Where(band => band.Kind == ReportBandKind.PageFooter));
            Assert.All(page.Bands.Where(band => band.Kind == ReportBandKind.ReportTitle), band => Assert.True(band.Bounds.Bottom <= footer.Bounds.Top));
        }
        await AssertExportedHeadersAsync(layout, levels);
    }

    /// <summary>表头判断对零、负数和超出行数的配置收敛，且不将越界行当成表头。</summary>
    [Theory]
    [InlineData(-1, 0)] [InlineData(0, 0)] [InlineData(2, 2)] [InlineData(99, 3)]
    public void HeaderRowMembershipIsBounded(int configured, int expected)
    {
        TableLayoutContent table = new() { HeaderRowCount = configured, Rows = [new(), new(), new()] };
        Assert.Equal(expected, Enumerable.Range(0, 3).Count(table.IsHeaderRow));
        Assert.False(table.IsHeaderRow(-1));
        Assert.False(table.IsHeaderRow(3));
    }

    /// <summary>显式关闭重复后，HTML和Word不能因存在逻辑表头而偷偷启用原生重复。</summary>
    [Fact]
    public async Task DisabledRepeatHeaderDoesNotEmitNativeRepeatMarkers()
    {
        MatrixObject matrix = new() { Name = "LongMatrix", Width = 100, Height = 8, DataSourceName = "Rows",
            RowExpression = "[Fields.Row]", ColumnExpression = "[Fields.C0]", ValueExpression = "[Fields.Amount]" };
        var layout = await BuildAsync(matrix, 1);
        Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components)).Content).RepeatHeader = false;
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        Assert.DoesNotContain("<thead>", Encoding.UTF8.GetString(html.Content));
        Assert.Contains("<tbody>", Encoding.UTF8.GetString(html.Content));
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(docx.Content);
        using MemoryStream stream = new(docx.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream document = archive.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Assert.Empty(XDocument.Load(document).Descendants(w + "tblHeader"));
    }

    private static async Task AssertExportedHeadersAsync(ReportLayoutDocument layout, int levels)
    {
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string markup = Encoding.UTF8.GetString(html.Content);
        var headerGroups = Regex.Matches(markup, "<thead>(.*?)</thead>", RegexOptions.Singleline);
        // 浏览器不能用单元格内容的最小高度给整行增高，否则最后几条明细或总计会落到表外。
        Assert.Equal(Regex.Matches(markup, "<td ").Count, Regex.Matches(markup, "class=\"table-cell-content\"").Count);
        Assert.Contains("position:relative;padding:0;", markup);
        Assert.Equal(layout.Pages.Count, headerGroups.Count);
        Assert.All(headerGroups.Cast<Match>(), group => Assert.Equal(levels, Regex.Matches(group.Value, "<tr ").Count));
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(docx.Content);
        using MemoryStream wordStream = new(docx.Content);
        using ZipArchive word = new(wordStream, ZipArchiveMode.Read);
        using Stream document = word.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XElement[] wordTables = XDocument.Load(document).Descendants(w + "tbl").ToArray();
        Assert.Equal(layout.Pages.Count, wordTables.Length);
        foreach (var table in wordTables)
        {
            XElement[] rows = table.Elements(w + "tr").ToArray();
            Assert.All(rows.Take(levels), row => Assert.NotNull(row.Element(w + "trPr")?.Element(w + "tblHeader")));
            Assert.All(rows.Skip(levels), row => Assert.Null(row.Element(w + "trPr")?.Element(w + "tblHeader")));
        }
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using MemoryStream excelStream = new(xlsx.Content);
        using ZipArchive excel = new(excelStream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream styleStream = excel.GetEntry("xl/styles.xml")!.Open();
        XElement styles = XDocument.Load(styleStream).Root!;
        XElement[] cellStyles = styles.Element(s + "cellXfs")!.Elements().ToArray();
        XElement[] fonts = styles.Element(s + "fonts")!.Elements().ToArray();
        string numberFormatId = (string)Assert.Single(styles.Descendants(s + "numFmt"), item => (string?)item.Attribute("formatCode") == "0.0%").Attribute("numFmtId")!;
        List<string> rawNumbers = [];
        for (int index = 1; index <= layout.Pages.Count; index++)
        {
            using Stream sheetStream = excel.GetEntry($"xl/worksheets/sheet{index}.xml")!.Open();
            XElement[] rows = XDocument.Load(sheetStream).Descendants(s + "row").Where(row => row.Elements(s + "c").Any()).ToArray();
            foreach (var row in rows.Take(levels)) foreach (var cell in row.Elements(s + "c"))
            {
                XElement style = cellStyles[int.Parse((string?)cell.Attribute("s") ?? "0")];
                Assert.NotNull(fonts[int.Parse((string)style.Attribute("fontId")!)].Element(s + "b"));
            }
            foreach (var cell in rows.SelectMany(row => row.Elements(s + "c")))
            {
                XElement style = cellStyles[int.Parse((string?)cell.Attribute("s") ?? "0")];
                if ((string?)style.Attribute("numFmtId") == numberFormatId) rawNumbers.Add(cell.Element(s + "v")!.Value);
            }
        }
        Assert.Equal(Enumerable.Repeat("0.125", 40).Concat(new[] { "2.5", "2.5" }), rawNumbers);
    }

    /// <summary>当前页只够部分表头时，整个表头及首行进入下一页，不在已有正文后强行溢出页脚。</summary>
    [Fact]
    public async Task HeaderAndFirstDetailMoveTogetherWhenRemainingSpaceIsInsufficient()
    {
        MatrixObject matrix = new() { Name = "LongMatrix", Width = 100, Height = 8, DataSourceName = "Rows",
            RowExpression = "[Fields.Row]", ValueExpression = "[Fields.Amount]",
            ColumnDimensions = [new() { Expression = "[Fields.C0]" }, new() { Expression = "[Fields.C1]" }, new() { Expression = "[Fields.C2]" }] };
        var layout = await BuildAsync(matrix, 1, 50);
        Assert.Equal(2, layout.Pages.Count);
        Assert.DoesNotContain(layout.Pages[0].Bands.SelectMany(band => band.Components), component => component.SourceName == "LongMatrix");
        var component = Assert.Single(layout.Pages[1].Bands.SelectMany(band => band.Components));
        var table = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(5, table.Rows.Count);
        Assert.Equal("R01", table.Rows[3].Cells[0].Text);
        var footer = Assert.Single(layout.Pages[1].Bands.Where(band => band.Kind == ReportBandKind.PageFooter));
        Assert.True(component.Bounds.Bottom <= footer.Bounds.Top);
    }

    private static async Task<ReportLayoutDocument> BuildAsync(MatrixObject matrix, int count, double introHeight = 0)
    {
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = 120, Height = 90,
            LeftMargin = 5, RightMargin = 5, TopMargin = 5, BottomMargin = 5 }, Bands =
            [new() { Kind = ReportBandKind.ReportTitle, Height = 8, Components = [matrix] }, new() { Kind = ReportBandKind.PageFooter, Height = 10 }] }] };
        if (introHeight > 0) report.Pages[0].Bands.Insert(0, new() { Kind = ReportBandKind.ReportTitle, Height = introHeight });
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", Enumerable.Range(1, count).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["Row"] = "R" + index.ToString("D2"), ["Amount"] = .125, ["C0"] = "2026", ["C1"] = "Q1", ["C2"] = "一月" })).ToArray()));
        BasicReportExpressionEvaluator evaluator = new();
        return await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }
}
