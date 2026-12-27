using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Compatibility.FastReport;
using System.IO.Compression;
using System.Xml.Linq;

namespace ArtsReport.Tests.Matrices;

/// <summary>宽Matrix物理分页验证，横向完整列与纵向行块共同保留原数值及标题。</summary>
public sealed class MatrixHorizontalPaginationTests
{
    /// <summary>固定FRX直接导入及保存重开均触发实际三页输出，跨页标题重复但明细与合计值不重复。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FixedFrxPagesKeepAllDataColumns(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-matrix-horizontal-pagination.frx"));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.True(matrix.HorizontalPagination);
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", Enumerable.Range(1, 7).Select(value => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = "R", ["C"] = value, ["V"] = value }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(3, layout.Pages.Count);
        var tables = layout.Pages.Select(page => Assert.IsType<TableLayoutContent>(Assert.Single(page.Bands.SelectMany(band => band.Components)).Content)).ToArray();
        Assert.All(tables, table => Assert.Equal("项目", table.Rows[0].Cells[0].Text));
        Assert.Equal(Enumerable.Range(1, 7).Select(value => (double)value).Append(28), tables.SelectMany(table => table.Rows.Single(row => row.Cells[0].Text == "R").Cells.Skip(1)).Select(cell => cell.NumericValue!.Value));
        Assert.Equal(60, matrix.Width, 10);
    }

    /// <summary>贴底不能跳过横向分页检查，混合组件也不能被丢弃；未支持的组合返回明确诊断。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task UnsupportedBandCombinationsFailExplicitly(bool bottom)
    {
        MatrixObject matrix = new() { Width = 200, Height = 8, HorizontalPagination = true,
            DataSourceName = "Rows", RowExpression = "R", ColumnExpression = "C" };
        ReportBand band = new() { Kind = ReportBandKind.ReportTitle, Height = 20, PrintOnBottom = bottom, Components = [matrix] };
        if (!bottom) band.Components.Add(new TextObject { Text = "不能丢失的辅助组件" });
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = 110, Height = 120 }, Bands = [band] }] };
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", [new ReportDataRow(new Dictionary<string, object?>())]));
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report,
            new() { ExecutionContext = context, EvaluateExpression = (expression, _) => expression }));
        Assert.Contains(bottom ? "PrintOnBottom" : "混合组件", error.Message);
    }

    /// <summary>三片横向数据各打印全部行，标题重复而数值列及总计列恰好输出一次；短纸同时触发纵向续页。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task WideMatrixPagesKeepUniqueValuesAndRepeatedRowTitles(bool shortPaper)
    {
        MatrixObject matrix = new() { Name = "Wide", Width = 60, Height = 8, DataSourceName = "Rows", RowExpression = "[Fields.R]",
            ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", RowHeaderMinWidth = 15, DataColumnMinWidth = 25,
            HorizontalPagination = true, ExcelNumberFormat = "0" };
        ReportDocument report = new() { Pages = [new() { Settings = new() { Width = 110, Height = shortPaper ? 44 : 120 },
            Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components = [matrix] }] }] };
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", Enumerable.Range(0, 14).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = "R" + index / 7, ["C"] = index % 7, ["V"] = index / 7 * 10 + index % 7 + 1 }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        if (shortPaper) Assert.Equal(6, layout.Pages.Count); else Assert.Equal(3, layout.Pages.Count);
        List<TableLayoutContent> tables = [];
        foreach (var page in layout.Pages)
        {
            LayoutComponent component = Assert.Single(page.Bands.SelectMany(band => band.Components));
            Assert.True(component.Bounds.Right <= 100.000001);
            Assert.True(component.Bounds.Bottom <= page.Height - 10 + .000001);
            var table = Assert.IsType<TableLayoutContent>(component.Content);
            Assert.Equal(1, table.HeaderColumnCount);
            Assert.Equal("项目", table.Rows[0].Cells[0].Text);
            Assert.False(table.HorizontalPagination); // 已物化片段不得再次切片。
            tables.Add(table);
        }
        foreach (int row in Enumerable.Range(0, 2))
        {
            TableLayoutRow[] rows = tables.SelectMany(table => table.Rows.Skip(table.HeaderRowCount)).Where(item => item.Cells[0].Text == "R" + row).ToArray();
            Assert.Equal(3, rows.Length);
            double[] actual = rows.SelectMany(item => item.Cells.Skip(1)).Select(cell => cell.NumericValue!.Value).ToArray();
            double[] values = Enumerable.Range(1, 7).Select(value => (double)(row * 10 + value)).ToArray();
            Assert.Equal(values.Append(values.Sum()), actual);
        }
        var totals = tables.SelectMany(table => table.Rows.Skip(table.HeaderRowCount)).Where(row => row.Cells[0].Text == "合计")
            .SelectMany(row => row.Cells.Skip(1)).Select(cell => cell.NumericValue!.Value);
        Assert.Equal(Enumerable.Range(1, 7).Select(value => (double)(10 + value * 2)).Append(126), totals);
        Assert.Equal(60, matrix.Width);
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using ZipArchive workbook = new(new MemoryStream(xlsx.Content), ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        for (int page = 0; page < tables.Count; page++)
        {
            using Stream sheet = workbook.GetEntry($"xl/worksheets/sheet{page + 1}.xml")!.Open();
            string[] expected = tables[page].Rows.SelectMany(row => row.Cells).Select(cell => cell.Text).Where(text => text.Length > 0).ToArray();
            string[] actual = XDocument.Load(sheet).Descendants(s + "c").Select(cell => cell.Element(s + "v")?.Value ?? string.Concat(cell.Descendants(s + "t").Select(text => text.Value)))
                .Where(text => text.Length > 0).ToArray();
            Assert.Equal(expected, actual);
        }
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(docx.Content);
        using ZipArchive word = new(new MemoryStream(docx.Content), ZipArchiveMode.Read);
        using Stream document = word.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XElement[] nativeTables = XDocument.Load(document).Descendants(w + "tbl").ToArray();
        Assert.Equal(tables.Count, nativeTables.Length);
        for (int page = 0; page < tables.Count; page++)
            Assert.Equal(tables[page].Rows.SelectMany(row => row.Cells).Select(cell => cell.Text).Where(text => text.Length > 0),
                nativeTables[page].Descendants(w + "t").Select(text => text.Value).Where(text => text.Length > 0));
    }

    /// <summary>父级表头跨两个片段时重复文字并重新计算跨度，正文数值、格式与样式不被写回原表。</summary>
    [Fact]
    public void SplitMergedHeaderKeepsStylesAndDoesNotMutateSource()
    {
        TableLayoutContent source = new() { HeaderColumnCount = 1, HeaderRowCount = 2, RepeatHeader = true, HorizontalPagination = true, ColumnWidths = [15, 25, 25, 25, 25], Rows =
            [new() { Cells = [new() { Text = "标题" }, new() { Text = "父组", ColumnSpan = 4, Background = "#123456", Bold = true }] },
             new() { Cells = [new() { Text = "项目" }, new() { Text = "A" }, new() { Text = "B" }, new() { Text = "C" }, new() { Text = "D" }] },
             new() { Cells = [new() { Text = "R" }, new() { Text = "1", NumericValue = 1, FormatString = "0.00" }, new() { Text = "2", NumericValue = 2 }, new() { Text = "3", NumericValue = 3 }, new() { Text = "4", NumericValue = 4 }] }] };
        var panels = MatrixHorizontalPaginator.Split(source, 115, 65, default);
        Assert.Equal(2, panels.Count);
        Assert.All(panels, panel => { Assert.Equal("父组", panel.Rows[0].Cells[1].Text); Assert.Equal(2, panel.Rows[0].Cells[1].ColumnSpan);
            Assert.True(panel.Rows[0].Cells[1].Bold); Assert.Equal("#123456", panel.Rows[0].Cells[1].Background); });
        Assert.Equal(new[] { 1d, 2, 3, 4 }, panels.SelectMany(panel => panel.Rows[2].Cells.Skip(1)).Select(cell => cell.NumericValue!.Value));
        Assert.Equal("0.00", panels[0].Rows[2].Cells[1].FormatString);
        panels[0].Rows[0].Cells[1].Text = "modified";
        Assert.Equal("父组", source.Rows[0].Cells[1].Text);
        Assert.Equal(4, source.Rows[0].Cells[1].ColumnSpan);
    }

    /// <summary>可用纸面放不下标题加一列时明确失败，不压缩最小列宽也不产生无限空白页。</summary>
    [Theory]
    [InlineData(15)] [InlineData(30)]
    public void ImpossibleWidthFailsExplicitly(double available)
    {
        TableLayoutContent table = new() { HeaderColumnCount = 1, ColumnWidths = [15, 25], Rows = [new() { Cells = [new() { Text = "R" }, new() { Text = "V" }] }] };
        Assert.Throws<ReportLayoutException>(() => MatrixHorizontalPaginator.Split(table, 40, available, default));
    }

    /// <summary>已取消调用优先返回原取消令牌，即使表结构本身非法，也不掩盖宿主取消请求。</summary>
    [Fact]
    public void PreCanceledHorizontalSplitPreservesToken()
    {
        using CancellationTokenSource source = new();
        source.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => MatrixHorizontalPaginator.Split(new(), 0, 0, source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
    }

    /// <summary>当前切片器不推断跨行占位；明确拒绝而非输出错位行列或修改源跨度。</summary>
    [Fact]
    public void CustomRowSpanFailsWithoutMutatingSource()
    {
        TableLayoutContent table = new() { HeaderColumnCount = 1, ColumnWidths = [15, 25, 25],
            Rows = [new() { Cells = [new() { Text = "R", RowSpan = 2 }, new() { Text = "1" }, new() { Text = "2" }] }] };
        Assert.Throws<ReportLayoutException>(() => MatrixHorizontalPaginator.Split(table, 65, 40, default));
        Assert.Equal(2, table.Rows[0].Cells[0].RowSpan);
        Assert.Equal(3, table.Rows[0].Cells.Count);
    }
}
