using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using Microsoft.Data.Sqlite;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>固定FRX三层交叉表经过真实SQL取数、模板往返、布局和原生Office输出的贯通回归。</summary>
public sealed class FrxMatrixHierarchyExportTests
{
    /// <summary>两轴三层交错输入均只关闭一次父组；Office保留所有明细、小计和总计的有序单元格。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SqliteHierarchyFrxReachesNativeOfficeTables(bool roundTrip)
    {
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-matrix-hierarchy-sqlite.frx"));
        var report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        Assert.Equal(2, report.Pages.Count);
        MatrixObject rowMatrix = Assert.IsType<MatrixObject>(Assert.Single(Assert.Single(report.Pages[0].Bands).Components));
        MatrixObject columnMatrix = Assert.IsType<MatrixObject>(Assert.Single(Assert.Single(report.Pages[1].Bands).Components));
        Assert.Equal(new[] { ReportSortDirection.None, ReportSortDirection.None, ReportSortDirection.Ascending }, rowMatrix.RowDimensions.Select(dimension => dimension.SortDirection));
        Assert.Equal(new[] { ReportSortDirection.None, ReportSortDirection.None, ReportSortDirection.Ascending }, columnMatrix.ColumnDimensions.Select(dimension => dimension.SortDirection));
        Assert.True(rowMatrix.ShowSubtotals);
        Assert.True(columnMatrix.ShowColumnSubtotals);
        // 工厂仅建立独立内存数据库，不使用模板中的连接串访问用户数据库或文件。
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report,
            new() { CreateDbConnection = _ => new SqliteConnection("Data Source=:memory:") });
        Assert.Equal(6, Assert.Single(context.Tables).Rows.Count);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(2, layout.Pages.Count);
        TableLayoutContent[] tables = layout.Pages.Select(page => Assert.IsType<TableLayoutContent>(
            Assert.Single(page.Bands.SelectMany(band => band.Components)).Content)).ToArray();
        string[] values = ["8", "1", "9", "4", "4", "13", "2", "16", "18", "32", "32", "50", "63"];
        Assert.Equal(values, tables[0].Rows.Skip(1).Select(row => row.Cells[3].Text));
        Assert.Equal(values, tables[1].Rows[3].Cells.Skip(1).Select(cell => cell.Text));
        Assert.Single(tables[0].Rows, row => row.Cells[0].Text == "B 小计");
        Assert.Single(tables[0].Rows, row => row.Cells[0].Text == "A 小计");
        Assert.Single(tables[1].Rows[0].Cells, cell => cell.Text == "B 小计");
        Assert.Single(tables[1].Rows[0].Cells, cell => cell.Text == "A 小计");
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        DocxExportTests.AssertValid(docx.Content);
        AssertOfficeCellOrder(xlsx.Content, docx.Content, tables);
    }

    /// <summary>读取可编辑表格的单元格而非媒体或缓存，精确比较非空单元格顺序，空的合并延续格不参与。</summary>
    private static void AssertOfficeCellOrder(byte[] xlsx, byte[] docx, TableLayoutContent[] tables)
    {
        using MemoryStream excelStream = new(xlsx);
        using ZipArchive excel = new(excelStream, ZipArchiveMode.Read);
        using MemoryStream wordStream = new(docx);
        using ZipArchive word = new(wordStream, ZipArchiveMode.Read);
        using Stream documentStream = word.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XElement[] wordTables = XDocument.Load(documentStream).Descendants(w + "tbl").ToArray();
        Assert.Equal(2, wordTables.Length);
        Assert.Equal(2, excel.Entries.Count(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)));
        for (int index = 0; index < tables.Length; index++)
        {
            string[] expected = tables[index].Rows.SelectMany(row => row.Cells).Select(cell => cell.Text).Where(text => text.Length > 0).ToArray();
            Assert.NotEmpty(expected);
            Assert.Equal(expected, wordTables[index].Descendants(w + "tc").Select(cell => string.Concat(cell.Descendants(w + "t").Select(text => text.Value))).Where(text => text.Length > 0));
            using Stream sheetStream = excel.GetEntry($"xl/worksheets/sheet{index + 1}.xml")!.Open();
            XDocument sheet = XDocument.Load(sheetStream);
            Assert.Equal(expected, sheet.Descendants(s + "c").Select(cell => cell.Element(s + "v")?.Value
                ?? string.Concat(cell.Descendants(s + "t").Select(text => text.Value))).Where(text => text.Length > 0));
            if (index == 1) Assert.NotEmpty(sheet.Descendants(s + "mergeCell"));
        }
        Assert.Empty(word.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
    }
}
