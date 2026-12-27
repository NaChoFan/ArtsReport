using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Matrices;

/// <summary>
/// 包含 Matrix 交叉表聚合、布局和模板往返测试。
/// </summary>
public sealed class MatrixTests
{
    /// <summary>仅未指定数据源才允许默认第一表；明确名称缺失必须诊断，不能输出其他表的汇总。</summary>
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData(" ")] [InlineData("不存在")]
    public async Task MatrixDoesNotSubstituteMissingNamedDataSource(string? name)
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        ((MatrixObject)report.Pages[0].Bands[0].Components[0]).DataSourceName = name;
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = CreateContext(),
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new() { ExecutionContext = context })
        });
        var content = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        if (name == "不存在")
            Assert.Contains("未找到", Assert.Single(Assert.Single(content.Rows).Cells).Text);
        else Assert.Equal("50", content.Rows[^1].Cells[^1].Text);
    }

    /// <summary>Matrix关联字段必须使用自身表名解析，求值结束后后续同Band组件仍使用外层上下文。</summary>
    [Fact]
    public async Task MatrixRelationEvaluationUsesOwnSourceAndRestoresOuterContext()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        ReportBand band = report.Pages[0].Bands[0];
        band.DataSourceName = "外层";
        MatrixObject matrix = (MatrixObject)band.Components[0];
        matrix.RowExpression = "[Fields.Parent.Region]";
        band.Components.Add(new TextObject { Name = "AfterMatrix", Expression = "outer-probe", Width = 20, Height = 5 });
        ReportExecutionContext context = CreateContext();
        context.CurrentDataSourceName = "宿主";
        context.SetTable(new("外层", []));
        context.SetTable(new("区域", [
            new(new Dictionary<string, object?> { ["Id"] = "华东", ["Region"] = "关联华东" }),
            new(new Dictionary<string, object?> { ["Id"] = "华南", ["Region"] = "关联华南" }) ]));
        report.DataRelations.Add(new() { Name = "Parent", ParentDataSourceName = "区域", ChildDataSourceName = "销售",
            ParentColumns = "Id", ChildColumns = "Region" });
        int relatedCalls = 0;
        int outerCalls = 0;
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) =>
            {
                if (expression == "outer-probe")
                {
                    Assert.Equal("外层", execution.CurrentDataSourceName);
                    outerCalls++;
                    return "外层保持";
                }
                if (expression == "[Fields.Parent.Region]")
                {
                    Assert.Equal("销售", execution.CurrentDataSourceName);
                    relatedCalls++;
                }
                return evaluator.Evaluate(expression, new() { ExecutionContext = execution });
            }
        });
        Assert.True(relatedCalls > 0);
        Assert.True(outerCalls > 0);
        Assert.Equal("宿主", context.CurrentDataSourceName);
        var content = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal("关联华东", content.Rows[1].Cells[0].Text);
        Assert.Equal("50", content.Rows[^1].Cells[^1].Text);
    }

    /// <summary>文化排序可能忽略NUL等字符，但小计父组必须按精确维度身份分开，不能把两个父组合并。</summary>
    [Fact]
    public async Task SubtotalsUseExactParentDimensionIdentity()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        MatrixObject matrix = (MatrixObject)report.Pages[0].Bands[0].Components[0];
        matrix.RowExpression = null;
        matrix.RowDimensions = [new() { Expression = "[Fields.Region]" }, new() { Expression = "[Fields.City]" }];
        matrix.ShowRowTotals = false;
        matrix.ShowColumnTotals = false;
        matrix.ShowSubtotals = true;
        ReportExecutionContext context = new();
        context.SetTable(new("销售", [
            new(new Dictionary<string, object?> { ["Region"] = "A\0", ["City"] = "X", ["Month"] = "列", ["Amount"] = 10 }),
            new(new Dictionary<string, object?> { ["Region"] = "A", ["City"] = "X", ["Month"] = "列", ["Amount"] = 20 }) ]));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution })
        });
        var content = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(5, content.Rows.Count);
        Assert.Equal("A\0 小计", content.Rows[2].Cells[0].Text);
        Assert.Equal("10", content.Rows[2].Cells[2].Text);
        Assert.Equal("A 小计", content.Rows[4].Cells[0].Text);
        Assert.Equal("20", content.Rows[4].Cells[2].Text);
    }

    /// <summary>原分隔符转义在相邻维度边界仍可碰撞；行轴和列轴都必须保留两个独立组合与各自聚合值。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task DimensionSeparatorCannotMergeDistinctKeys(bool columnAxis, bool reverse)
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        MatrixObject matrix = (MatrixObject)report.Pages[0].Bands[0].Components[0];
        matrix.ShowRowTotals = false;
        matrix.ShowColumnTotals = false;
        matrix.ShowSubtotals = false;
        matrix.ShowColumnSubtotals = false;
        List<MatrixDimensionDefinition> dimensions = [new() { Expression = "[Fields.First]" }, new() { Expression = "[Fields.Second]" }];
        if (columnAxis) { matrix.ColumnExpression = null; matrix.ColumnDimensions = dimensions; }
        else { matrix.RowExpression = null; matrix.RowDimensions = dimensions; }
        ReportDataRow[] rows = [
            new(new Dictionary<string, object?> { ["First"] = "A\u001f", ["Second"] = "B", ["Region"] = "行", ["Month"] = "列", ["Amount"] = 10 }),
            new(new Dictionary<string, object?> { ["First"] = "A", ["Second"] = "\u001fB", ["Region"] = "行", ["Month"] = "列", ["Amount"] = 20 }) ];
        if (reverse) Array.Reverse(rows);
        ReportExecutionContext context = new();
        context.SetTable(new("销售", rows));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution })
        });
        TableLayoutContent content = Assert.IsType<TableLayoutContent>(Assert.Single(Assert.Single(layout.Pages).Bands.Single().Components).Content);
        if (columnAxis)
        {
            Assert.Equal(3, content.Rows.Count);
            Assert.Equal(reverse ? new[] { "行", "20", "10" } : new[] { "行", "10", "20" }, content.Rows[2].Cells.Select(cell => cell.Text));
            Assert.Equal(3, content.Rows[0].Cells.Count);
        }
        else
        {
            Assert.Equal(3, content.Rows.Count);
            Assert.Equal(rows.Select(row => row.Get("First")), content.Rows.Skip(1).Select(row => (object?)row.Cells[0].Text));
            Assert.Equal(reverse ? new[] { "20", "10" } : new[] { "10", "20" }, content.Rows.Skip(1).Select(row => row.Cells[2].Text));
        }
    }

    /// <summary>
    /// 验证 Matrix 可以按两个维度求和并生成行列合计。
    /// </summary>
    [Fact]
    public async Task MatrixBuildsPivotTableWithRowAndColumnTotals()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        ReportExecutionContext context = CreateContext();
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, executionContext) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = executionContext }),
        });

        LayoutComponent component = Assert.Single(Assert.Single(layout.Pages).Bands.Single().Components);
        Assert.Equal(nameof(MatrixObject), component.ComponentKind);
        TableLayoutContent matrix = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal(["区域", "一月", "二月", "合计"], matrix.Rows[0].Cells.Select(cell => cell.Text));
        Assert.Equal(["华东", "10", "20", "30"], matrix.Rows[1].Cells.Select(cell => cell.Text));
        Assert.Equal(["华南", "5", "15", "20"], matrix.Rows[2].Cells.Select(cell => cell.Text));
        Assert.Equal(["合计", "15", "35", "50"], matrix.Rows[3].Cells.Select(cell => cell.Text));
    }

    /// <summary>
    /// 验证 Count 聚合不依赖数值表达式，并统计每个维度组合的记录数。
    /// </summary>
    [Fact]
    public async Task MatrixCountAggregateDoesNotRequireValueExpression()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Count);
        MatrixObject matrixObject = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrixObject.ValueExpression = null;
        ReportExecutionContext context = CreateContext();
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, executionContext) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = executionContext }),
        });

        TableLayoutContent matrix = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(["华东", "1", "1", "2"], matrix.Rows[1].Cells.Select(cell => cell.Text));
        Assert.Equal(["合计", "2", "2", "4"], matrix.Rows[3].Cells.Select(cell => cell.Text));
    }

    /// <summary>
    /// 验证 Matrix 支持多级行列维度、逐级排序以及空维度和空单元格文本。
    /// </summary>
    [Fact]
    public async Task MatrixBuildsMultipleDimensionLevelsWithSortingAndEmptyText()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        MatrixObject matrixObject = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrixObject.RowExpression = null;
        matrixObject.ColumnExpression = null;
        matrixObject.EmptyCellText = "-";
        matrixObject.NullDimensionText = "未分类";
        matrixObject.RowDimensions =
        [
            new MatrixDimensionDefinition { Expression = "[Fields.Area]", Title = "大区", SortDirection = ReportSortDirection.Ascending },
            new MatrixDimensionDefinition { Expression = "[Fields.City]", Title = "城市", SortDirection = ReportSortDirection.Descending },
        ];
        matrixObject.ColumnDimensions =
        [
            new MatrixDimensionDefinition { Expression = "[Fields.Year]", Title = "年度", SortDirection = ReportSortDirection.Descending },
            new MatrixDimensionDefinition { Expression = "[Fields.Quarter]", Title = "季度", SortDirection = ReportSortDirection.Ascending },
        ];
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("销售",
        [
            CreateMultiRow("华东", "上海", "2025", "Q1", 10),
            CreateMultiRow("华东", "上海", "2025", "Q2", 20),
            CreateMultiRow("华南", "深圳", "2025", "Q1", 5),
            CreateMultiRow(null, "广州", "2026", "Q1", 8),
        ]));
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, executionContext) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = executionContext }),
        });

        TableLayoutContent matrix = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(["", "", "2026", "2025", ""], matrix.Rows[0].Cells.Select(cell => cell.Text));
        Assert.Equal([1, 1, 1, 2, 1], matrix.Rows[0].Cells.Select(cell => cell.ColumnSpan));
        Assert.Equal(["大区", "城市", "Q1", "Q1", "Q2", "合计"], matrix.Rows[1].Cells.Select(cell => cell.Text));
        Assert.Equal(["华东", "上海", "-", "10", "20", "30"], matrix.Rows[2].Cells.Select(cell => cell.Text));
        RenderResult htmlResult = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        Assert.Contains("colspan=\"2\"", Encoding.UTF8.GetString(htmlResult.Content), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["华南", "深圳", "-", "5", "-", "5"], matrix.Rows[3].Cells.Select(cell => cell.Text));
        Assert.Equal(["未分类", "广州", "8", "-", "-", "8"], matrix.Rows[4].Cells.Select(cell => cell.Text));
    }
    /// <summary>验证多级行维度在父级变化处生成小计，并使用当前 Matrix 聚合规则。</summary>
    [Fact]
    public async Task MatrixBuildsParentSubtotals()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        MatrixObject matrixObject = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrixObject.RowExpression = null;
        matrixObject.ShowSubtotals = true;
        matrixObject.SubtotalText = "小计";
        matrixObject.RowDimensions = [new MatrixDimensionDefinition { Expression = "[Fields.Area]", Title = "大区" }, new MatrixDimensionDefinition { Expression = "[Fields.City]", Title = "城市" }];
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("销售", [CreateMultiRow("华东", "上海", "2025", "一月", 10), CreateMultiRow("华东", "杭州", "2025", "一月", 20), CreateMultiRow("华南", "深圳", "2025", "一月", 5)]));
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = execution }) });
        TableLayoutContent matrix = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Contains(matrix.Rows, row => row.Cells[0].Text == "华东 小计" && row.Cells[^1].Text == "30");
        Assert.Contains(matrix.Rows, row => row.Cells[0].Text == "华南 小计" && row.Cells[^1].Text == "5");
        Assert.Equal("35", matrix.Rows[^1].Cells[^1].Text);
    }

    /// <summary>验证多级列维度在父组末尾生成小计列，且行总计不会重复累计这些小计。</summary>
    [Fact]
    public async Task MatrixBuildsParentColumnSubtotalsWithoutDoubleCounting()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        MatrixObject matrixObject = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrixObject.ColumnExpression = null;
        matrixObject.ShowColumnSubtotals = true;
        matrixObject.ColumnSubtotalText = "小计";
        matrixObject.ColumnDimensions =
        [
            new MatrixDimensionDefinition { Expression = "[Fields.Year]", Title = "年度" },
            new MatrixDimensionDefinition { Expression = "[Fields.Quarter]", Title = "季度" },
        ];
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("销售",
        [
            CreateMultiRow("华东", "上海", "2025", "Q1", 10),
            CreateMultiRow("华东", "上海", "2025", "Q2", 20),
            CreateMultiRow("华东", "上海", "2026", "Q1", 5),
        ]));
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = execution }),
        });

        TableLayoutContent matrix = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(["2025", "2025 小计", "2026", "2026 小计", ""], matrix.Rows[0].Cells.Skip(1).Select(cell => cell.Text));
        Assert.Equal(["Q1", "Q2", "", "Q1", "", "合计"], matrix.Rows[1].Cells.Skip(1).Select(cell => cell.Text));
        Assert.Equal(["10", "20", "30", "5", "5", "35"], matrix.Rows[2].Cells.Skip(1).Select(cell => cell.Text));

        FrxReportTemplateSerializer serializer = new();
        await using MemoryStream stream = new();
        await serializer.WriteAsync(report, stream, new ReportSaveOptions());
        stream.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(stream, new ReportLoadOptions());
        MatrixObject reloaded = Assert.IsType<MatrixObject>(Assert.Single(Assert.Single(Assert.Single(roundTripped.Pages).Bands).Components));
        Assert.True(reloaded.ShowColumnSubtotals);
        Assert.Equal("小计", reloaded.ColumnSubtotalText);
    }
    /// <summary>验证 Matrix 聚合值条件样式区分明细与合计，并贯通 HTML、PDF 和 XLSX。</summary>
    [Fact]
    public async Task MatrixConditionalCellStylesFlowToAllRenderers()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        MatrixObject matrixObject = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        matrixObject.CellStyleRules =
        [
            new MatrixCellStyleRule { Name = "高值", MinimumValue = 15, Target = MatrixCellStyleTarget.Detail, Foreground = "#B42318", Background = "#FEE2E2", Bold = true },
            new MatrixCellStyleRule { Name = "合计", MinimumValue = 30, Target = MatrixCellStyleTarget.Totals, Background = "#DBEAFE", Italic = true },
        ];
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = CreateContext(),
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = execution }),
        });

        TableLayoutContent matrix = Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
        TableLayoutCell highDetail = matrix.Rows[1].Cells[2];
        Assert.Equal("20", highDetail.Text);
        Assert.Equal("#B42318", highDetail.Foreground);
        Assert.Equal("#FEE2E2", highDetail.Background);
        Assert.True(highDetail.Bold);
        TableLayoutCell rowTotal = matrix.Rows[1].Cells[3];
        Assert.Equal("30", rowTotal.Text);
        Assert.Equal("#DBEAFE", rowTotal.Background);
        Assert.True(rowTotal.Italic);
        Assert.Null(matrix.Rows[1].Cells[1].Background);

        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout })).Content);
        Assert.Contains("color:#B42318", html, StringComparison.Ordinal);
        Assert.Contains("background-color:#DBEAFE", html, StringComparison.Ordinal);
        RenderResult pdf = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.StartsWith("%PDF-1.", Encoding.ASCII.GetString(pdf.Content, 0, 8), StringComparison.Ordinal);

        RenderResult xlsx = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Xlsx });
        using MemoryStream stream = new(xlsx.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        using Stream stylesStream = archive.GetEntry("xl/styles.xml")!.Open();
        XDocument styles = XDocument.Load(stylesStream);
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Contains(styles.Descendants(spreadsheet + "fgColor"), color => color.Attribute("rgb")?.Value == "FFFEE2E2");
        Assert.Contains(styles.Descendants(spreadsheet + "fgColor"), color => color.Attribute("rgb")?.Value == "FFDBEAFE");
    }
    /// <summary>
    /// 验证 Matrix 通过统一表格布局输出 HTML 和 PDF。
    /// </summary>
    [Fact]
    public async Task MatrixRendersToHtmlAndPdf()
    {
        ReportDocument report = CreateReport(MatrixAggregateKind.Sum);
        ReportExecutionContext context = CreateContext();
        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, executionContext) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = executionContext }),
        });

        RenderResult htmlResult = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(htmlResult.Content);
        Assert.Contains("<table>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("华东", html, StringComparison.Ordinal);
        Assert.Contains("50", html, StringComparison.Ordinal);

        RenderResult pdfResult = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.True(pdfResult.Content.Length > 500);
        Assert.Equal("%PDF-1.", Encoding.ASCII.GetString(pdfResult.Content, 0, 7));
    }
    /// <summary>
    /// 验证 JSON 和 XML 模板均可完整保留 Matrix 定义。
    /// </summary>
    /// <param name="fileName">用于选择序列化器的模板文件名。</param>
    [Theory]
    [InlineData("matrix.artsreport.json")]
    [InlineData("matrix.artsreport.xml")]
    public async Task MatrixCanRoundTrip(string fileName)
    {
        ReportTemplateService service = new();
        ReportDocument report = CreateReport(MatrixAggregateKind.Average);
        MatrixObject source = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        source.RowDimensions =
        [
            new MatrixDimensionDefinition { Expression = "[Fields.Region]", Title = "区域", SortDirection = ReportSortDirection.Descending },
            new MatrixDimensionDefinition { Expression = "[Fields.City]", Title = "城市" },
        ];
        source.ColumnDimensions =
        [
            new MatrixDimensionDefinition { Expression = "[Fields.Year]", Title = "年度", SortDirection = ReportSortDirection.Ascending },
        ];
        source.NullDimensionText = "未分类";
        source.EmptyCellText = "-";
        source.CellStyleRules = [new MatrixCellStyleRule { Name = "负数", MaximumValue = -0.01, Target = MatrixCellStyleTarget.Detail, Foreground = "#ff0000", Bold = true }];
        await using MemoryStream stream = new();

        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;
        ReportDocument loaded = await service.LoadAsync(stream, fileName);

        MatrixObject matrix = Assert.IsType<MatrixObject>(loaded.Pages[0].Bands[0].Components[0]);
        Assert.Equal("销售", matrix.DataSourceName);
        Assert.Equal("[Fields.Region]", matrix.RowExpression);
        Assert.Equal("[Fields.Month]", matrix.ColumnExpression);
        Assert.Equal("[Fields.Amount]", matrix.ValueExpression);
        Assert.Equal(MatrixAggregateKind.Average, matrix.AggregateKind);
        Assert.True(matrix.ShowRowTotals);
        Assert.True(matrix.ShowColumnTotals);
        Assert.Equal(2, matrix.RowDimensions.Count);
        Assert.Equal("[Fields.City]", matrix.RowDimensions[1].Expression);
        Assert.Equal(ReportSortDirection.Descending, matrix.RowDimensions[0].SortDirection);
        Assert.Single(matrix.ColumnDimensions);
        Assert.Equal("未分类", matrix.NullDimensionText);
        Assert.Equal("-", matrix.EmptyCellText);
        MatrixCellStyleRule roundTrippedRule = Assert.Single(matrix.CellStyleRules);
        Assert.Equal(-0.01, roundTrippedRule.MaximumValue);
        Assert.Equal("#ff0000", roundTrippedRule.Foreground);
        Assert.True(roundTrippedRule.Bold);
    }

    private static ReportDocument CreateReport(MatrixAggregateKind aggregateKind)
    {
        return new ReportDocument
        {
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Name = "MatrixBand",
                            Kind = ReportBandKind.ReportTitle,
                            Height = 40,
                            Components =
                            [
                                new MatrixObject
                                {
                                    Name = "SalesMatrix",
                                    DataSourceName = "销售",
                                    RowExpression = "[Fields.Region]",
                                    ColumnExpression = "[Fields.Month]",
                                    ValueExpression = "[Fields.Amount]",
                                    AggregateKind = aggregateKind,
                                    CornerText = "区域",
                                    Width = 120,
                                    Height = 32,
                                },
                            ],
                        },
                    ],
                },
            ],
        };
    }

    private static ReportExecutionContext CreateContext()
    {
        ReportExecutionContext context = new();
        context.SetTable(new ReportDataTable("销售",
        [
            CreateRow("华东", "一月", 10),
            CreateRow("华东", "二月", 20),
            CreateRow("华南", "一月", 5),
            CreateRow("华南", "二月", 15),
        ]));
        return context;
    }

    private static ReportDataRow CreateMultiRow(string? area, string city, string year, string quarter, double amount)
    {
        return new ReportDataRow(new Dictionary<string, object?>
        {
            ["Area"] = area,
            ["City"] = city,
            ["Year"] = year,
            ["Quarter"] = quarter,
            ["Amount"] = amount,
        });
    }
    private static ReportDataRow CreateRow(string region, string month, double amount)
    {
        return new ReportDataRow(new Dictionary<string, object?>
        {
            ["Region"] = region,
            ["Month"] = month,
            ["Amount"] = amount,
        });
    }
}
