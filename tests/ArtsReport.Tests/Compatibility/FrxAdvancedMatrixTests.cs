using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility;

/// <summary>从原生 AdvMatrix 描述符树导入真实字段和单元格聚合，检查排版、再保存、导出和有损诊断。</summary>
public sealed class FrxAdvancedMatrixTests
{
    /// <summary>双轴分别分组、排序和合并，重复坐标应聚合。转换后的普通矩阵重开仍保持相同交叉汇总。</summary>
    /// <returns>模板导入、两次真实准备及工作表检查完成的任务。</returns>
    [Fact]
    public async Task NativeTreeProducesMergedHeadersAndTypedCrossTotals()
    {
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        using var input = Input(Sample());
        var report = await serializer.ReadAsync(input, options);
        for (int pass = 0; pass < 2; pass++)
        {
            var matrix = Assert.IsType<MatrixObject>(Assert.Single(report.Pages[0].Bands[0].Components));
            Assert.Equal("Sales", matrix.DataSourceName);
            Assert.Equal("[Fields.Amount]", matrix.ValueExpression);
            Assert.Equal(new[] { "[Fields.Region]", "[Fields.Store]" }, matrix.RowDimensions.Select(item => item.Expression));
            Assert.Equal(new[] { "[Fields.Year]", "[Fields.Quarter]" }, matrix.ColumnDimensions.Select(item => item.Expression));
            Assert.Equal(ReportSortDirection.Descending, matrix.ColumnDimensions[0].SortDirection);
            Assert.True(matrix.ShowSubtotals && matrix.ShowColumnSubtotals && matrix.ShowColumnTotals && matrix.ShowRowTotals);
            Assert.True(matrix.UseNativeRowHeaders && matrix.UseNativeColumnHeaders && matrix.UseNativeCorner);

            var layout = await PrepareAsync(report);
            var table = Table(layout);
            Assert.Equal(2, table.HeaderRowCount);
            Assert.Equal(2, table.HeaderColumnCount);
            Assert.Equal(8, table.Rows.Count);
            Assert.Equal("2026", table.Rows[0].Cells[2].Text);
            Assert.Equal(3, table.Rows[0].Cells[2].ColumnSpan);
            Assert.Equal(3, table.Rows[2].Cells[0].RowSpan);
            Assert.Equal("年度小计", table.Rows[1].Cells[2].Text);
            Assert.Equal("地区小计", table.Rows[4].Cells[0].Text);
            Assert.Equal(25d, table.Rows[2].Cells[3].NumericValue);
            Assert.Equal(55d, table.Rows[4].Cells[3].NumericValue);
            Assert.Equal(65d, table.Rows[4].Cells[^1].NumericValue);
            Assert.Equal(95d, table.Rows[^1].Cells[3].NumericValue);
            Assert.Equal(105d, table.Rows[^1].Cells[^1].NumericValue);
            Assert.Equal("#d0e6e0", table.Rows[4].Cells[3].Background);
            Assert.Equal(2, table.Rows[^1].Cells[0].ColumnSpan);
            if (pass == 0)
            {
                using var saved = new MemoryStream();
                await serializer.WriteAsync(report, saved, new ReportSaveOptions());
                saved.Position = 0;
                Assert.Single(XDocument.Load(saved).Descendants("MatrixObject"));
                saved.Position = 0;
                report = await serializer.ReadAsync(saved, options);
                continue;
            }

            var workbook = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
            using var archive = new ZipArchive(new MemoryStream(workbook.Content), ZipArchiveMode.Read);
            using var worksheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var xml = XDocument.Load(worksheet);
            XNamespace ns = xml.Root!.Name.Namespace;
            Assert.Contains(xml.Descendants(ns + "v"), value => value.Value == "105");
            Assert.NotEmpty(xml.Descendants(ns + "mergeCell"));
        }
        Assert.Empty(options.Diagnostics);
    }

    /// <summary>同一地区的金额、笔数与均价独立聚合。排序取主指标合计，交叉总计按真实记录数重新合并。</summary>
    /// <param name="format">统一模型的再保存格式。</param>
    /// <returns>正式导入、另存、重开和行指标布局核对任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task RowMeasuresAndSortByTotalsSurviveRoundTrip(string format)
    {
        var templates = new ReportTemplateService([new FrxReportTemplateSerializer(), new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer()]);
        using var input = Input(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-advmatrix-row-measures.frx")));
        var imported = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        using var saved = new MemoryStream();
        await templates.SaveAsync(saved, "rows." + format, imported);
        saved.Position = 0;
        var report = await templates.LoadAsync(saved, "rows." + format);
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.True(matrix.RowDimensions[0].SortByTotal);
        Assert.True(matrix.ColumnDimensions[0].SortByTotal);
        Assert.Equal(new[] { "金额", "笔数", "均价" }, matrix.RowMeasures.Select(m => m.Title));
        Assert.Equal(MatrixAggregateKind.Count, matrix.RowMeasures[1].AggregateKind);
        var table = Table(await PrepareAsync(report));
        Assert.Equal(10, table.Rows.Count);
        Assert.Equal(2, table.HeaderColumnCount);
        Assert.Equal("指标", table.Rows[0].Cells[1].Text);
        Assert.Equal("2026", table.Rows[0].Cells[2].Text);
        Assert.Equal("West", table.Rows[1].Cells[0].Text);
        Assert.Equal(3, table.Rows[1].Cells[0].RowSpan);
        Assert.Equal("East", table.Rows[4].Cells[0].Text);
        Assert.Equal(65d, table.Rows[4].Cells[^1].NumericValue);
        Assert.Equal(4d, table.Rows[5].Cells[^1].NumericValue);
        Assert.Equal(16.25d, table.Rows[6].Cells[^1].NumericValue);
        Assert.Equal(105d, table.Rows[7].Cells[^1].NumericValue);
        Assert.Equal(5d, table.Rows[8].Cells[^1].NumericValue);
        Assert.Equal(21d, table.Rows[9].Cells[^1].NumericValue);
    }

    /// <summary>原生模板未显式提供所有列宽时启用自动尺寸。测量期间新增指标列和跨指标的纵向标题仍须对齐。</summary>
    /// <returns>验证多指标排版在测量、分组及汇总后的逻辑列数和数值。</returns>
    [Fact]
    public async Task AutoSizingUsesExpandedMeasureColumnCount()
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-advmatrix-row-measures.frx"));
        document.Descendants("AdvMatrixObject").Single().Attribute("AutoSize")!.Remove();
        document.Descendants("TableColumn").Attributes("Width").Remove();
        using var input = Input(document.ToString());
        var options = new ReportLoadOptions();
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Contains(options.Diagnostics, issue => issue.Code == "FRX_MATRIX_TEMPLATE_UNSUPPORTED");
        var table = Table(await PrepareAsync(report));
        Assert.Equal(5, table.ColumnWidths.Count);
        Assert.Equal(3, table.Rows[1].Cells[0].RowSpan);
        Assert.Equal(21d, table.Rows[^1].Cells[^1].NumericValue);
    }

    /// <summary>按合计值排序在各层分别生效。关掉总计显示也必须保留排序依据，子级不能跨父路径。</summary>
    /// <returns>检查地区、年度及季度兄弟节点排序结果的任务。</returns>
    [Fact]
    public async Task NestedTotalSortDoesNotRequireVisibleTotals()
    {
        var document = XDocument.Parse(Sample());
        foreach (var descriptor in document.Descendants("Descriptor").Where(d => d.Attribute("Expression") is not null))
        {
            descriptor.SetAttributeValue("SortByTotal", "Sum([Sales.Amount])");
            descriptor.SetAttributeValue("Sort", "Ascending");
        }
        using var input = Input(document.ToString());
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrix.ShowRowTotals = false;
        matrix.ShowColumnTotals = false;
        var grid = Table(await PrepareAsync(report));
        Assert.Equal("West", grid.Rows[2].Cells[0].Text);
        Assert.Equal("2025", grid.Rows[0].Cells[2].Text);
        Assert.Equal(new[] { "1", "年度小计", "2", "1", "年度小计" }, grid.Rows[1].Cells.Select(c => c.Text));
    }

    /// <summary>检查聚合运算来自数值格公式。平均值基于原始记录加权，不能取分组平均值的算术平均。</summary>
    /// <param name="function">实际表格原型中使用的单一函数。</param>
    /// <param name="expected">所有原始行的预期聚合。</param>
    /// <returns>真实布局结果的验证任务。</returns>
    [Theory]
    [InlineData("Avg", 21)]
    [InlineData("Min", 5)]
    [InlineData("Max", 40)]
    [InlineData("Count", 5)]
    public async Task EveryValueCellUsesTheDeclaredAggregate(string function, double expected)
    {
        string xml = Sample().Replace("[Sum(", $"[{function}(", StringComparison.Ordinal);
        using var input = Input(xml);
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var table = Table(await PrepareAsync(report));
        Assert.Equal(expected, table.Rows[^1].Cells[^1].NumericValue);
        if (function == "Avg") Assert.Equal(16.25d, table.Rows[4].Cells[^1].NumericValue);
    }

    /// <summary>只有叶描述符时原生轴没有隐式汇总，不能继承普通矩阵默认开启总计的策略。</summary>
    /// <returns>确认单层无汇总矩阵投影的任务。</returns>
    [Fact]
    public async Task MissingStaticSiblingsDoNotCreateImplicitTotals()
    {
        using var input = Input("""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Title" Height="80">
              <AdvMatrixObject Name="Pivot" DataSource="Sales" AutoSize="false">
                <Columns><Descriptor Expression="[Sales.Year]"/></Columns>
                <Rows><Descriptor Expression="[Sales.Region]"/></Rows>
                <TableColumn Width="90"/><TableColumn Width="100"/>
                <TableRow Height="25"><TableCell Text="地区"/><TableCell Text="[Year]"/></TableRow>
                <TableRow Height="25"><TableCell Text="[Region]"/><TableCell Text="[Count()]"/></TableRow>
              </AdvMatrixObject>
            </ReportTitleBand></ReportPage></Report>
            """);
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.False(matrix.ShowColumnTotals);
        Assert.False(matrix.ShowRowTotals);
        var table = Table(await PrepareAsync(report));
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal(3, table.Rows[1].Cells.Count);
        Assert.Equal("3", table.Rows[1].Cells[2].Text);
    }

    /// <summary>对有损的分支、过滤、定制运算和交互，在原始节点报告行号。不能保证数据范围的组件在宽松模式整体跳过。</summary>
    /// <param name="scenario">修改样例的具体特征。</param>
    /// <param name="code">期望的首个稳定诊断代码。</param>
    /// <param name="kept">能否使用原静态数据语义保留该组件。</param>
    /// <returns>宽松诊断和严格拒绝验证完成的任务。</returns>
    [Theory]
    [InlineData("parallel", "FRX_ADVMATRIX_AXIS_UNSUPPORTED", false)]
    [InlineData("filter", "FRX_ADVMATRIX_GROUP_UNSUPPORTED", false)]
    [InlineData("top", "FRX_ADVMATRIX_GROUP_UNSUPPORTED", false)]
    [InlineData("grid", "FRX_ADVMATRIX_GRID_UNSUPPORTED", false)]
    [InlineData("mixed", "FRX_ADVMATRIX_MEASURE_UNSUPPORTED", false)]
    [InlineData("custom", "FRX_ADVMATRIX_MEASURE_UNSUPPORTED", false)]
    [InlineData("sort", "FRX_ADVMATRIX_SORT_UNSUPPORTED", true)]
    [InlineData("button", "FRX_ADVMATRIX_INTERACTION_UNSUPPORTED", true)]
    public async Task UnsupportedElementsRetainOriginalPath(string scenario, string code, bool kept)
    {
        var xml = XDocument.Parse(Sample());
        var matrix = xml.Descendants("AdvMatrixObject").Single();
        var row = matrix.Element("Rows")!.Elements().First();
        var cell = matrix.Elements("TableRow").Last().Elements("TableCell").Last();
        switch (scenario)
        {
            case "parallel": row.AddAfterSelf(new XElement("Descriptor", new XAttribute("Expression", "[Sales.Store]"))); break;
            case "filter": row.SetAttributeValue("Filter", "[Sales.Amount] > 1"); break;
            case "top": row.SetAttributeValue("TopN.Count", 3); break;
            case "grid": cell.Remove(); break;
            case "mixed": cell.SetAttributeValue("Text", "[Max([Sales.Amount])]"); break;
            case "custom": cell.SetAttributeValue("Text", "[_Sum([Sales.Amount])]"); break;
            case "sort": row.SetAttributeValue("SortByTotal", "Avg([Sales.Amount])"); break;
            case "button": cell.Add(new XElement("MatrixSortButton")); break;
        }

        var serializer = new FrxReportTemplateSerializer();
        using var input = Input(xml.ToString());
        var options = new ReportLoadOptions();
        var report = await serializer.ReadAsync(input, options);
        Assert.Equal(kept, report.Pages[0].Bands[0].Components.OfType<MatrixObject>().Any());
        var issue = options.Diagnostics.First();
        Assert.Equal(code, issue.Code);
        Assert.True(issue.Line > 0);
        Assert.Contains("AdvMatrixObject[SalesByQuarter]", issue.Path);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>读取随测试复制的原生结构回归样例，不访问远端。</summary>
    /// <returns>可在测试内修改的独立 XML 文本。</returns>
    private static string Sample() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-advmatrix-regional-sales.frx"));

    /// <summary>把样例文字转换成正式模板读取器使用的 UTF-8 流。</summary>
    /// <param name="xml">单份 FRX 内容。</param>
    /// <returns>由调用者释放的内存流。</returns>
    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    /// <summary>取出唯一矩阵，要求输出为真实网格而非错误文字。</summary>
    /// <param name="layout">已准备布局。</param>
    /// <returns>报表中的动态表格。</returns>
    private static TableLayoutContent Table(ReportLayoutDocument layout)
        => Assert.IsType<TableLayoutContent>(Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);

    /// <summary>以五条记录准备报表，包含同一单元格多笔金额和不同记录数的地区。</summary>
    /// <param name="report">已导入的报表定义。</param>
    /// <returns>经过正式表达式引擎和矩阵布局引擎处理的报表。</returns>
    private static Task<ReportLayoutDocument> PrepareAsync(ReportDocument report)
    {
        (string Region, string Store, int Year, int Quarter, decimal Amount)[] data =
        [
            ("East", "A", 2025, 1, 10), ("East", "A", 2026, 2, 20), ("East", "B", 2026, 1, 30),
            ("West", "C", 2026, 1, 40), ("East", "A", 2026, 2, 5),
        ];
        ReportExecutionContext context = new();
        context.SetTable(new("Sales", data.Select(row => new ReportDataRow(new Dictionary<string, object?>
        {
            ["Region"] = row.Region, ["Store"] = row.Store, ["Year"] = row.Year, ["Quarter"] = row.Quarter, ["Amount"] = row.Amount,
        }))));
        BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }
}
