using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Matrices;

/// <summary>Matrix聚合前过滤在模板、表达式、取消及上下文作用域上的真实运行回归。</summary>
public sealed class MatrixFilterTests
{
    /// <summary>Matrix嵌在另一源的带中，关联过滤仍从自己源的子行导航父表，并恢复宿主解析器与上下文。</summary>
    [Fact]
    public async Task RelatedFilterStartsFromMatrixSourceRatherThanHostBand()
    {
        var matrix = Matrix(); matrix.FilterExpression = "[Fields.Parents.Enabled]";
        var report = Report(matrix); report.Pages[0].Bands[0].DataSourceName = "Host";
        report.DataRelations.Add(new() { Name = "ParentsRows", ParentDataSourceName = "Parents", ChildDataSourceName = "Rows", ParentColumns = "Id", ChildColumns = "ParentId" });
        ReportDataRow outside = new();
        Func<string, ReportDataRow, string, object?> previousResolver = (_, _, _) => false;
        ReportExecutionContext context = new() { CurrentRow = outside, CurrentDataSourceName = "Host", ResolveRelatedFieldValue = previousResolver };
        context.SetTable(new("Host", [outside]));
        context.SetTable(new("Parents", [new(new Dictionary<string, object?> { ["Id"] = 1, ["Enabled"] = true }), new(new Dictionary<string, object?> { ["Id"] = 2, ["Enabled"] = false })]));
        context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["ParentId"] = 1, ["R"] = "keep", ["C"] = "C", ["V"] = 4 }),
            new(new Dictionary<string, object?> { ["ParentId"] = 2, ["R"] = "discard", ["C"] = "discard", ["V"] = 8 })]));
        BasicReportExpressionEvaluator evaluator = new();
        var result = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(4, Table(result).Rows[1].Cells[1].NumericValue);
        Assert.DoesNotContain(Table(result).Rows.SelectMany(row => row.Cells), cell => cell.Text == "discard");
        Assert.Same(outside, context.CurrentRow);
        Assert.Equal("Host", context.CurrentDataSourceName);
        Assert.Same(previousResolver, context.ResolveRelatedFieldValue);
    }

    /// <summary>原生FRX Filter在直接读取与保存重开后都执行过滤，严格导入不再报告Filter不支持。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task NativeFilterSampleExecutesBeforeAggregation(bool roundTrip)
    {
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-filter.frx"));
        FrxReportTemplateSerializer serializer = new();
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await serializer.ReadAsync(input, options);
        if (roundTrip)
        {
            using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
            report = await serializer.ReadAsync(saved, options);
        }
        Assert.Empty(options.Diagnostics);
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", [Row("discard", "discard", 1, true), Row("keep", "C", 4, true), Row("keep", "C", 8, true)]));
        BasicReportExpressionEvaluator evaluator = new();
        var result = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(2, Table(result).Rows.Count);
        Assert.Equal(12, Table(result).Rows[1].Cells[1].NumericValue);
    }

    /// <summary>三格式往返后复杂条件仍排除全部无效维度，五种聚合的明细和总计只消费留下的源记录。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task FilterRoundTripKeepsOnlyAcceptedRecords(TemplateFormat format)
    {
        foreach (MatrixAggregateKind aggregate in Enum.GetValues<MatrixAggregateKind>())
        {
            var matrix = Matrix();
            matrix.AggregateKind = aggregate;
            ReportDocument report = Report(matrix);
            IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            ReportLoadOptions load = new() { RejectUnsupportedContent = true };
            report = await serializer.ReadAsync(saved, load);
            Assert.Empty(load.Diagnostics);
            matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
            Assert.Equal(Matrix().FilterExpression, matrix.FilterExpression);
            ReportDataRow outside = new();
            ReportExecutionContext context = new() { CurrentRow = outside, CurrentDataSourceName = "Host" };
            context.Parameters.Set("Cutoff", 3);
            context.SetTable(new("Rows", [Row("keep", "C", 4, true), Row("keep", "C", 8, true), Row("discard", "discard", 1, true), Row("disabled", "disabled", 100, false)]));
            BasicReportExpressionEvaluator evaluator = new();
            var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
                EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
            var table = Table(layout);
            Assert.Equal(3, table.Rows.Count); // 表头、唯一留下的维度、总计。
            Assert.DoesNotContain(table.Rows.SelectMany(row => row.Cells), cell => cell.Text is "discard" or "disabled");
            double expected = aggregate switch { MatrixAggregateKind.Count => 2, MatrixAggregateKind.Average => 6, MatrixAggregateKind.Minimum => 4, MatrixAggregateKind.Maximum => 8, _ => 12 };
            Assert.Equal(expected, table.Rows[1].Cells[1].NumericValue);
            Assert.Equal(expected, table.Rows[^1].Cells[^1].NumericValue);
            Assert.Equal(4, context.Tables.Single().Rows.Count);
            Assert.Same(outside, context.CurrentRow);
            Assert.Equal("Host", context.CurrentDataSourceName);
        }
    }

    /// <summary>全部排除时不求维度/数值，结果无数据维度；源表仍保留全部原始记录。</summary>
    [Fact]
    public async Task RejectAllSkipsDimensionAndValueCallbacks()
    {
        var matrix = Matrix(); matrix.FilterExpression = "reject";
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [Row("bad", "bad", 1, true)]));
        int calls = 0;
        var result = await new ReportLayoutEngine().LayoutAsync(Report(matrix), new() { ExecutionContext = context,
            EvaluateExpression = (expression, _) => { Assert.Equal("reject", expression); calls++; return false; } });
        Assert.Equal(1, calls);
        Assert.Equal(2, Table(result).Rows.Count);
        Assert.DoesNotContain(Table(result).Rows.SelectMany(row => row.Cells), cell => cell.Text == "bad");
        Assert.Single(context.Tables.Single().Rows);
    }

    /// <summary>非布尔结果不作真值转换，失败后恢复外部行及数据源，不返回错误汇总。</summary>
    [Theory]
    [InlineData(null)] [InlineData("true")] [InlineData(1)]
    public async Task NonBooleanFilterFailsAndRestoresContext(object? value)
    {
        ReportDataRow outside = new();
        ReportExecutionContext context = new() { CurrentRow = outside, CurrentDataSourceName = "Host" };
        context.SetTable(new("Rows", [Row("bad", "bad", 1, true)]));
        await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(Report(Matrix()),
            new() { ExecutionContext = context, EvaluateExpression = (_, _) => value }));
        Assert.Same(outside, context.CurrentRow);
        Assert.Equal("Host", context.CurrentDataSourceName);
    }

    /// <summary>宿主过滤回调取消后立即停止，不再求维度或数值，保留原取消令牌并恢复求值委托身份。</summary>
    [Fact]
    public async Task FilterCancellationStopsBeforeDimensions()
    {
        using CancellationTokenSource cancellation = new();
        ReportDataRow outside = new();
        ReportExecutionContext context = new() { CurrentRow = outside, CurrentDataSourceName = "Host" };
        context.SetTable(new("Rows", [Row("bad", "bad", 1, true)]));
        int calls = 0;
        ReportLayoutOptions options = new() { ExecutionContext = context, EvaluateExpression = (_, _) => { calls++; cancellation.Cancel(); return true; } };
        var original = options.EvaluateExpression;
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(Report(Matrix()), options, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, calls);
        Assert.Same(outside, context.CurrentRow);
        Assert.Equal("Host", context.CurrentDataSourceName);
        Assert.Same(original, options.EvaluateExpression);
    }

    /// <summary>显式过滤没有求值器时不能将字符串当true继续聚合。</summary>
    [Fact]
    public async Task MissingEvaluatorFailsExplicitly()
    {
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [Row("bad", "bad", 1, true)]));
        await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(Report(Matrix()), new() { ExecutionContext = context }));
    }

    /// <summary>创建包含参数、括号和取反的生产过滤定义。</summary>
    private static MatrixObject Matrix() => new() { Name = "Filtered", Width = 90, Height = 8, DataSourceName = "Rows", RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", ExcelNumberFormat = "0",
        FilterExpression = "([Fields.V] >= [Parameters.Cutoff]) && !([Fields.Enabled] == false)" };
    /// <summary>把Matrix放入独立带，不让外部数据带过滤替代本次Matrix过滤。</summary>
    private static ReportDocument Report(MatrixObject matrix) => new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components = [matrix] }] }] };
    /// <summary>创建独立记录，保留被过滤记录的不可见维度作为错误探针。</summary>
    private static ReportDataRow Row(string row, string column, double value, bool enabled) => new(new Dictionary<string, object?> { ["R"] = row, ["C"] = column, ["V"] = value, ["Enabled"] = enabled });
    /// <summary>从生产布局中提取唯一Matrix表，不用直接构造输出掩盖执行链问题。</summary>
    private static TableLayoutContent Table(ReportLayoutDocument result) => Assert.IsType<TableLayoutContent>(Assert.Single(result.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)).Content);
}
