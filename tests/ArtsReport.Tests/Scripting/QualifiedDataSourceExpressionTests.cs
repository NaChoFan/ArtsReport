using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>使用合成数据核对显式源名与旧式 Fields 在当前行、关联表、带规划和汇总中的语义。</summary>
public sealed class QualifiedDataSourceExpressionTests
{
    /// <summary>先声明引用者再声明依赖列，混用中文表名、旧式 Fields 和短列名时按实际先后取值，字面量中的自身引用不成环。</summary>
    /// <returns>在真实布局准备中计算各列并验证行中最终数值的任务。</returns>
    [Fact]
    public async Task CalculatedFieldsUseQualifiedDependenciesWithoutFollowingQuotedReferences()
    {
        ReportDataSource source = new()
        {
            Name = "门诊.处方-表",
            Fields =
            [
                new() { Name = "总额", Expression = "[门诊.处方-表.含税] + 1" },
                new() { Name = "含税", Expression = "[Fields.金额] + 2" },
                new() { Name = "金额", Expression = "[单价] * 3" },
                new() { Name = "单价", Expression = "[门诊.处方-表.原价]" },
                new() { Name = "说明", Expression = "\"[门诊.处方-表.说明] [Fields.说明]\"" },
            ],
        };
        ReportDataRow row = new(new Dictionary<string, object?> { ["原价"] = 5 });
        ReportExecutionContext context = new();
        context.SetTable(new(source.Name, [row]));
        BasicReportExpressionEvaluator evaluator = new();
        await new ReportLayoutEngine().LayoutAsync(new() { DataSources = [source], Pages = [new()] }, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
        Assert.Equal(18m, Convert.ToDecimal(row.Get("总额")));
        Assert.Equal("[门诊.处方-表.说明] [Fields.说明]", row.Get("说明"));
    }

    /// <summary>显式数据源和旧式引用组成的环在改写任何数据行前即被拒绝，并保留发生循环的数据源名。</summary>
    /// <returns>验证依赖排序拒绝循环且不执行计算的任务。</returns>
    [Fact]
    public async Task QualifiedAndLegacyCalculatedFieldCycleIsRejected()
    {
        ReportDataSource source = new()
        {
            Name = "明细",
            Fields = [new() { Name = "甲", Expression = "[明细.乙]" }, new() { Name = "乙", Expression = "[Fields.甲]" }],
        };
        ReportExecutionContext context = new();
        context.SetTable(new(source.Name, [new()]));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ReportLayoutEngine().LayoutAsync(new() { DataSources = [source] }, new()
            {
                ExecutionContext = context,
                EvaluateExpression = (_, _) => throw new InvalidOperationException("不应进入计算阶段。"),
            }));
        Assert.Contains("明细", error.Message);
        Assert.Contains("循环引用", error.Message);
    }

    /// <summary>排序、分组、过滤及其校验均应使用数据带绑定的内部源名，关系路径只移除一次当前源前缀。</summary>
    /// <param name="source">本次使用的数据源内部名，覆盖带点号和连接符的表名。</param>
    /// <returns>完成真实数据解析、分组、分页和逐行组件取值的任务。</returns>
    [Theory]
    [InlineData("处方明细")]
    [InlineData("处方.明细-表")]
    public async Task QualifiedPathsDrivePlanningAndRelationArithmetic(string source)
    {
        ReportBand data = new()
        {
            Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = source, Height = 10,
            FilterExpression = $"[{source}.数量] > 1 && [Fields.数量] < 8",
            SortExpression = $"[{source}.数量]", SortDirection = ReportSortDirection.Ascending,
            Components =
            [
                new TextObject { Name = "Name", Expression = $"[{source}.药名]", Width = 35, Height = 8 },
                new TextObject { Name = "Amount", Expression = $"[{source}.药典.单价] * [{source}.数量]", Left = 40, Width = 30, Height = 8 },
            ],
        };
        ReportBand group = new()
        {
            Name = "Group1", Kind = ReportBandKind.GroupHeader, Height = 8,
            GroupExpression = $"[{source}.药典.类别]",
            Components = [new TextObject { Name = "Category", Expression = $"[{source}.药典.类别]", Width = 40, Height = 8 }],
        };
        ReportDocument report = new()
        {
            DataSources =
            [
                new() { Name = source, Kind = ReportDataSourceKind.Json, Source = """
                    [{"药名":"丙","编码":1,"数量":4},{"药名":"乙","编码":2,"数量":3},
                     {"药名":"甲","编码":2,"数量":2},{"药名":"过滤","编码":1,"数量":1}]
                    """ },
                new() { Name = "目录", Kind = ReportDataSourceKind.Json, Source = """
                    [{"编码":1,"类别":"袋","单价":5},{"编码":2,"类别":"盒","单价":3}]
                    """ },
            ],
            DataRelations = [new() { Name = "药典", ParentDataSourceName = "目录", ChildDataSourceName = source,
                ParentColumns = "编码", ChildColumns = "编码" }],
            Pages = [new() { Bands = [group, data] }],
        };
        Assert.Equal("数量", Assert.Single(ReportBandExpressionReferences.GetFilterFieldPaths(data.FilterExpression, source)));
        Assert.Equal("数量", Assert.Single(ReportBandExpressionReferences.GetSortFieldPaths(data)).FieldPath);
        Assert.Equal("药典.类别", ReportBandExpressionReferences.GetGroupFieldPath(group.GroupExpression, source));

        var context = await new ReportDataService().ResolveAsync(report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
        var values = Assert.Single(layout.Pages).Bands.SelectMany(band => band.Components)
            .Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text);
        Assert.Equal(["盒", "甲", "6", "乙", "9", "袋", "丙", "20"], values);
    }

    /// <summary>页脚的图表与交叉表仍按自己的行迭代，后续普通文字则恢复读取本页最后一条明细。</summary>
    /// <returns>完成图表、交叉表及页脚文本的真实布局验证任务。</returns>
    [Fact]
    public async Task ChartAndMatrixInFooterReadTheirOwnRowsAndRestoreLastPrintedRow()
    {
        ReportBand footer = new()
        {
            Name = "Footer", Kind = ReportBandKind.PageFooter, Height = 75,
            Components =
            [
                new ChartObject { Name = "Chart", DataSourceName = "明细", Width = 80, Height = 50,
                    CategoryExpression = "[明细.名称]", ValueExpression = "[明细.数量]" },
                new MatrixObject { Name = "Matrix", DataSourceName = "明细", Left = 85, Width = 80, Height = 50,
                    RowExpression = "[明细.名称]", ColumnExpression = "[明细.单位]", ValueExpression = "[明细.数量]",
                    ShowColumnTotals = false, ShowRowTotals = false },
                new TextObject { Name = "Last", Top = 55, Width = 50, Height = 8, Expression = "[明细.名称]" },
            ],
        };
        ReportDocument report = new()
        {
            DataSources = [new() { Name = "明细", Kind = ReportDataSourceKind.Json,
                Source = """[{"名称":"甲","数量":2,"单位":"盒"},{"名称":"乙","数量":3,"单位":"盒"}]""" }],
            Pages = [new() { Bands = [new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "明细", Height = 10 }, footer] }],
        };
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = await new ReportDataService().ResolveAsync(report),
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
        var output = Assert.Single(Assert.Single(layout.Pages).Bands, band => band.Kind == ReportBandKind.PageFooter);
        var chart = Assert.IsType<ChartLayoutContent>(output.Components[0].Content);
        Assert.Equal(["甲", "乙"], chart.Points.Select(point => point.Category));
        Assert.Equal([2d, 3d], chart.Points.Select(point => point.Value));
        var matrix = Assert.IsType<TableLayoutContent>(output.Components[1].Content);
        Assert.Equal(["甲", "乙"], matrix.Rows.Skip(matrix.HeaderRowCount).Select(row => row.Cells[0].Text));
        Assert.Equal("乙", Assert.IsType<TextLayoutContent>(output.Components[2].Content).Text);
    }

    /// <summary>页脚逐行汇总仅消费该表已输出的记录，不重复累计末行或独立表的同名列，计算后恢复页脚视图。</summary>
    [Fact]
    public void QualifiedAggregateUsesOnlyRowsPrintedInScopeAndRestoresFooter()
    {
        ReportDataRow first = new(new Dictionary<string, object?> { ["数量"] = 2 });
        ReportDataRow last = new(new Dictionary<string, object?> { ["数量"] = 3 });
        ReportDataRow next = new(new Dictionary<string, object?> { ["数量"] = 100 });
        ReportDataRow other = new(new Dictionary<string, object?> { ["数量"] = 99 });
        ReportExecutionContext context = new()
        {
            CurrentRow = next, CurrentDataSourceName = "明细", CurrentGroupRows = [first, other, last],
            FooterRows = new Dictionary<string, ReportDataRow> { ["明细"] = last },
        };
        context.SetTable(new("明细", [first, last, next]));
        context.SetTable(new("独立表", [other]));
        BasicReportExpressionEvaluator evaluator = new();
        ExpressionEvaluationOptions options = new() { ExecutionContext = context };
        Assert.Equal(5m, evaluator.Evaluate("Sum([明细.数量])", options));
        Assert.Equal(3, evaluator.Evaluate("[明细.数量]", options));
        Assert.Same(next, context.CurrentRow);
        context.FooterRows = null;
        context.CurrentDataSourceName = null;
        Assert.Equal(10m, evaluator.Evaluate("Sum([明细.数量] * 2)", options));
        Assert.Null(context.CurrentDataSourceName);
        Assert.Same(next, context.CurrentRow);
    }

    /// <summary>完整数据源名优先于短前缀；真实空值不走关系回退，其他表仍取首行，不混入当前行的同名字段。</summary>
    [Fact]
    public void DottedSourcePreservesPhysicalNullsAndIndependentRows()
    {
        ReportDataRow current = new(new Dictionary<string, object?> { ["目录.名称"] = null, ["数量"] = 3 });
        ReportExecutionContext context = new()
        {
            CurrentRow = current, CurrentDataSourceName = "A.B",
            ResolveRelatedFieldValue = (_, _, _) => throw new InvalidOperationException("真实空值不应访问关系。"),
        };
        context.SetTable(new("A", [new(new Dictionary<string, object?> { ["数量"] = 7, ["B.数量"] = 90 })]));
        context.SetTable(new("A.B", [new(), current]));
        BasicReportExpressionEvaluator evaluator = new();
        ExpressionEvaluationOptions options = new() { ExecutionContext = context };
        Assert.Null(evaluator.Evaluate("[a.b.目录.名称]", options));
        Assert.Equal(3, evaluator.Evaluate("[A.B.数量]", options));
        Assert.Equal(7, evaluator.Evaluate("[A.数量]", options));
    }
}
