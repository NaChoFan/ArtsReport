using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证布局内部取消传递、同步回调返回后的复核，以及宿主作用域恢复。</summary>
public sealed class MatrixCancellationTests
{
    /// <summary>在行维度/列维度/数值回调中取消，不能继续下一表达式或返回部分布局，复用选项后仍能成功。</summary>
    [Theory]
    [InlineData("[Fields.R]", 1)] [InlineData("[Fields.C]", 2)] [InlineData("[Fields.V]", 3)]
    public async Task CallbackCancellationStopsImmediatelyAndRestoresScope(string cancelExpression, int expectedCalls)
    {
        using CancellationTokenSource cancellation = new();
        using CancellationTokenSource previousScope = new();
        ReportDataRow outside = new(new Dictionary<string, object?> { ["Outside"] = "host" });
        ReportExecutionContext context = new() { CurrentRow = outside, CurrentDataSourceName = "Host", CurrentPageNumber = 77, AbsolutePageNumber = 88, TotalPages = 99 };
        Func<string, ReportDataRow, string, object?> resolver = (_, _, _) => "host resolver";
        context.ResolveRelatedFieldValue = resolver;
        context.SetTable(new("Rows", Enumerable.Range(0, 1000).Select(index => new ReportDataRow(new Dictionary<string, object?>
            { ["R"] = index, ["C"] = index % 5, ["V"] = 1 }))));
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 20, Components =
            [new MatrixObject { Width = 100, Height = 8, DataSourceName = "Rows", RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]" }] }] }] };
        List<string> calls = [];
        bool cancel = true;
        ReportLayoutOptions options = new() { ExecutionContext = context, RuntimeCancellationToken = previousScope.Token,
            EvaluateExpression = (expression, execution) =>
            {
                calls.Add(expression);
                if (cancel && expression == cancelExpression) cancellation.Cancel();
                return execution.CurrentRow?.Get(expression[8..^1]);
            } };
        ReportLayoutEngine engine = new();
        var previousEvaluator = options.EvaluateExpression;
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.LayoutAsync(report, options, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(expectedCalls, calls.Count);
        Assert.Same(outside, context.CurrentRow);
        Assert.Equal("Host", context.CurrentDataSourceName);
        Assert.Same(resolver, context.ResolveRelatedFieldValue);
        Assert.Equal(77, context.CurrentPageNumber);
        Assert.Equal(88, context.AbsolutePageNumber);
        Assert.Equal(99, context.TotalPages);
        Assert.Equal(previousScope.Token, options.RuntimeCancellationToken);
        Assert.Same(previousEvaluator, options.EvaluateExpression);
        cancel = false;
        var retry = await engine.LayoutAsync(report, options);
        Assert.NotEmpty(retry.Pages);
        Assert.Equal(previousScope.Token, options.RuntimeCancellationToken);
        Assert.Same(outside, context.CurrentRow);
    }

    /// <summary>计算字段同步回调取消后，不写入本次返回值，并恢复求值函数与当前行。</summary>
    [Fact]
    public async Task CalculatedCallbackCancellationDoesNotCommitReturnedValue()
    {
        using CancellationTokenSource cancellation = new();
        ReportDataRow row = new(new Dictionary<string, object?> { ["Base"] = 1 });
        ReportDataRow outside = new();
        ReportExecutionContext context = new() { CurrentRow = outside };
        context.SetTable(new("Rows", [row]));
        ReportDocument report = new() { DataSources = [new() { Name = "Rows", Fields = [new() { Name = "Calculated", Expression = "[Fields.Base]" }] }] };
        ReportLayoutOptions options = new() { ExecutionContext = context, EvaluateExpression = (_, _) => { cancellation.Cancel(); return 123; } };
        var previousEvaluator = options.EvaluateExpression;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, options, cancellation.Token));
        Assert.False(row.TryGet("Calculated", out _));
        Assert.Same(outside, context.CurrentRow);
        Assert.Same(previousEvaluator, options.EvaluateExpression);
        Assert.Equal(default, options.RuntimeCancellationToken);
    }

    /// <summary>已取消的空文档也必须失败，不可借无页面绕过取消入口。</summary>
    [Fact]
    public async Task PreCanceledEmptyDocumentDoesNotPublishSuccess()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        ReportLayoutOptions options = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(new(), options, cancellation.Token));
        Assert.Equal(default, options.RuntimeCancellationToken);
    }

    /// <summary>内部索引范围、行组、总合计和单格枚举在消费中取消也必须停止，且保留原令牌。</summary>
    [Theory]
    [InlineData("range")] [InlineData("rows")] [InlineData("values")] [InlineData("cell")]
    public void SparseIndexCancellationStopsLazyConsumption(string mode)
    {
        using CancellationTokenSource cancellation = new();
        MatrixSparseBucketIndex<int> index = new(new Dictionary<(string, string), int> { [("R", "A")] = 1, [("R", "B")] = 2 },
            new Dictionary<string, int> { ["A"] = 0, ["B"] = 1 }, cancellation.Token);
        IEnumerable<int> source = mode switch { "rows" => index.GetRows(["R"], 0, 2), "values" => index.Values, "cell" => index.GetCell("R", "A"), _ => index.GetRange("R", 0, 2) };
        using IEnumerator<int> iterator = source.GetEnumerator();
        Assert.True(iterator.MoveNext());
        Assert.Equal(1, iterator.Current);
        cancellation.Cancel();
        var error = Assert.ThrowsAny<OperationCanceledException>(() => iterator.MoveNext());
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }
}
