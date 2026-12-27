using System.Collections.ObjectModel;
using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Data.Objects;

/// <summary>验证显式字段投影、快照和取消；不能通过反射未知业务对象制造AOT假成功。</summary>
public sealed class ObjectSourceProjectionTests
{
    /// <summary>注册不枚举源，解析时每行一次，允许中文/decimal/null且不反射未选择的属性。</summary>
    [Fact]
    public async Task ProjectionIsLazyAndDoesNotTouchUnselectedProperties()
    {
        int calls = 0;
        ReportDataResolveOptions options = new();
        options.SetObjectSource("Rows", new[] { new BusinessRow("商品", 12.5m), new BusinessRow("第二行", 2m) }, item =>
        {
            calls++;
            return new Dictionary<string, object?> { ["Name"] = item.Name, ["Amount"] = item.Amount, ["Optional"] = null };
        });
        Assert.Equal(0, calls);
        ReportDataTable table = await Resolve(options);
        Assert.Equal(2, calls);
        Assert.Equal("商品", table.Rows[0].Get("name"));
        Assert.Equal(12.5m, table.Rows[0].Get("amount"));
        Assert.True(table.Rows[0].TryGet("Optional", out object? value));
        Assert.Null(value);
    }

    /// <summary>输入字典与已有数据行均复制为新行，计算字段不修改宿主状态。</summary>
    [Fact]
    public async Task DictionariesAndRowsAreIndependentSnapshots()
    {
        Dictionary<string, object?> mutable = new() { ["Name"] = "字典" };
        ReportDataRow original = new(new Dictionary<string, object?> { ["Name"] = "数据行" });
        IReadOnlyDictionary<string, object?> readOnly = new ReadOnlyDictionary<string, object?>(mutable);
        ReportDataResolveOptions options = new() { ObjectSources = { ["Rows"] = new object[] { mutable, readOnly, original } } };
        ReportDataTable table = await Resolve(options);
        foreach (ReportDataRow row in table.Rows) row.Set("Name", "运行时修改");
        Assert.Equal("字典", mutable["Name"]);
        Assert.Equal("数据行", original.Get("Name"));
    }

    /// <summary>投影不能返回null来伪装空行；宿主需明确选择空字典或含空值字段。</summary>
    [Fact]
    public async Task NullProjectionIsAnExplicitError()
    {
        ReportDataResolveOptions options = new();
        options.SetObjectSource("Rows", new[] { 1 }, _ => null!);
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => Resolve(options));
        Assert.Contains("投影返回了null", error.Message, StringComparison.Ordinal);
    }

    /// <summary>逐行取消阻止剩余投影，不能等到所有业务数据读取后才观察令牌。</summary>
    [Fact]
    public async Task CancellationStopsFurtherProjections()
    {
        using CancellationTokenSource cancellation = new();
        int calls = 0;
        ReportDataResolveOptions options = new();
        options.SetObjectSource("Rows", Enumerable.Range(1, 100), item =>
        {
            calls++;
            if (calls == 2) cancellation.Cancel();
            return new Dictionary<string, object?> { ["Value"] = item };
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Resolve(options, cancellation.Token));
        Assert.Equal(2, calls);
    }

    /// <summary>取消发生在解析前时不读取数据或执行投影。</summary>
    [Fact]
    public async Task PreCanceledResolutionDoesNotProject()
    {
        using CancellationTokenSource cancellation = new(); cancellation.Cancel();
        int calls = 0;
        ReportDataResolveOptions options = new();
        options.SetObjectSource("Rows", new[] { 1 }, _ => { calls++; return new Dictionary<string, object?>(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Resolve(options, cancellation.Token));
        Assert.Equal(0, calls);
    }

    /// <summary>非法注册不覆盖已经存在的数据源。</summary>
    [Fact]
    public void InvalidRegistrationLeavesExistingSourceUntouched()
    {
        object existing = new();
        ReportDataResolveOptions options = new() { ObjectSources = { ["Rows"] = existing } };
        Assert.Throws<ArgumentException>(() => options.SetObjectSource(" ", new[] { 1 }, _ => new Dictionary<string, object?>()));
        Assert.Throws<ArgumentNullException>(() => options.SetObjectSource<int>("Rows", null!, _ => new Dictionary<string, object?>()));
        Assert.Throws<ArgumentNullException>(() => options.SetObjectSource("Rows", new[] { 1 }, null!));
        Assert.Same(existing, options.ObjectSources["Rows"]);
    }

    private static Task<ReportDataTable> Resolve(ReportDataResolveOptions options, CancellationToken cancellation = default)
        => new ObjectDataSourceResolver().ResolveAsync(new ReportDataSource { Name = "Rows", Kind = ReportDataSourceKind.Object }, options, cancellation);

    private sealed record BusinessRow(string Name, decimal Amount)
    {
        public string Unselected => throw new InvalidOperationException("不应反射这个业务属性。");
    }
}
