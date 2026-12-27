using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Data.Objects;

/// <summary>共享对象批次的离线契约；不查询设备、不连接数据库、不把扩展点当成完整层级注册。</summary>
public sealed class ObjectDataBatchTests
{
    /// <summary>同组按模板顺序只读一次，禁用成员不请求，跨SQL绑定不触发连接或改变模板。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveMembersShareOneReadAndIsolatedMetadata(bool reverse)
    {
        ReportDocument report = Model("Parent", "Child", "Disabled");
        report.DataSources[2].Enabled = false;
        report.DataSources[0].Fields.Add(new() { Name = "Code", Path = "Customer.Code" });
        report.Parameters.Add(new() { Name = "Default", DefaultValue = "默认" });
        report.Parameters.Add(new() { Name = "Override", DefaultValue = "模板默认" });
        if (reverse) report.DataSources.Reverse();
        ReportDataResolveOptions options = new() { CreateDbConnection = _ => throw new Exception("禁止连接数据库") };
        options.Parameters.Set("Override", "运行时");
        Batch batch = new((context, _) =>
        {
            Assert.Equal(reverse ? new[] { "Child", "Parent" } : new[] { "Parent", "Child" }, context.Sources.Select(item => item.Name));
            Assert.Equal("默认", context.Parameters.Get("Default")); Assert.Equal("运行时", context.Parameters.Get("Override"));
            foreach (var source in context.Sources)
            {
                Assert.Equal(ReportDataSourceKind.Object, source.Kind); Assert.Empty(source.Source);
                Assert.Null(source.Query); Assert.Null(source.ConnectionName); Assert.Empty(source.Parameters);
            }
            var parent = context.Sources.Single(item => item.Name == "Parent");
            parent.Fields[0].Path = "Changed";
            var result = context.Sources.Select(item => Table(item.Name, 12.5m)).ToArray();
            parent.Name = "Mutated";
            return Task.FromResult<IReadOnlyList<ReportDataTable>>(result);
        });
        options.SetObjectBatch(["Parent", "Child", "Disabled"], batch);
        var resolved = await new ReportDataService().ResolveAsync(report, options);
        Assert.Equal(1, batch.Calls); Assert.Equal(2, resolved.Tables.Count);
        Assert.False(resolved.TryGetTable("Disabled", out _));
        var original = report.DataSources.Single(item => item.Name == "Parent");
        Assert.Equal("Customer.Code", original.Fields[0].Path); Assert.Equal("secret-query", original.Query);
        Assert.Equal(ReportDataSourceKind.Sql, original.Kind); Assert.Null(options.Parameters.Get("Default"));
        Assert.Equal(12.5m, resolved.Tables.First().Rows[0].Get("Value"));
    }

    /// <summary>复用选项不复用行；源顺序改变也不会增加本次枚举次数。</summary>
    [Fact]
    public async Task RepeatedResolveReadsFreshValuesAndCopiesRows()
    {
        int value = 1; ReportDataTable supplied = Table("A", value);
        Batch batch = new((context, _) => Task.FromResult<IReadOnlyList<ReportDataTable>>([supplied, Table("B", value)]));
        ReportDataResolveOptions options = new(); options.SetObjectBatch(["A", "B"], batch);
        ReportDocument report = Model("A", "B"); ReportDataService service = new();
        var first = await service.ResolveAsync(report, options);
        value = 2; supplied.Rows[0].Set("Value", value); supplied.Name = "a";
        report.DataSources.Reverse(); var second = await service.ResolveAsync(report, options);
        Assert.Equal(2, batch.Calls);
        Assert.Equal(1, first.Tables.Single(item => item.Name == "A").Rows[0].Get("Value"));
        Assert.Equal(2, second.Tables.Single(item => item.Name == "a").Rows[0].Get("Value"));
    }

    /// <summary>提供者的Equals不能把不同注册实例合并。</summary>
    [Fact]
    public async Task DistinctEqualProvidersRemainSeparate()
    {
        Batch left = new(), right = new(); Assert.True(left.Equals(right));
        ReportDataResolveOptions options = new(); options.SetObjectBatch(["A"], left); options.SetObjectBatch(["B"], right);
        var result = await new ReportDataService().ResolveAsync(Model("A", "B"), options);
        Assert.Equal(2, result.Tables.Count); Assert.Equal(1, left.Calls); Assert.Equal(1, right.Calls);
    }

    /// <summary>只有禁用成员时不调用提供者，双绑定也不读取禁用表。</summary>
    [Fact]
    public async Task DisabledGroupDoesNotExecute()
    {
        Batch batch = new(); ReportDataResolveOptions options = new(); options.SetObjectBatch(["A"], batch);
        options.InlineJsonSources["A"] = "invalid"; var report = Model("A"); report.DataSources[0].Enabled = false;
        Assert.Empty((await new ReportDataService().ResolveAsync(report, options)).Tables); Assert.Equal(0, batch.Calls);
    }

    /// <summary>缺表、额外表、空集合/行和重复大小写均不得伪装成成功或进行隐式重试。</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("duplicate")]
    [InlineData("null-list")]
    [InlineData("null-table")]
    [InlineData("null-rows")]
    [InlineData("null-row")]
    [InlineData("renamed-request")]
    public async Task InvalidBatchFailsAsWhole(string mode)
    {
        Batch batch = new((context, _) =>
        {
            IReadOnlyList<ReportDataTable> result = mode switch
            {
                "missing" => [Table("A", 1)],
                "extra" => [Table("A", 1), Table("B", 2), Table("C", 3)],
                "duplicate" => [Table("A", 1), Table("a", 2)],
                "null-list" => null!, "null-table" => [null!],
                "null-rows" => [new() { Name = "A", Rows = null! }, Table("B", 2)],
                "null-row" => [new() { Name = "A", Rows = [null!] }, Table("B", 2)],
                _ => [Table("Changed", 1), Table("B", 2)],
            };
            context.Sources[0].Name = "Changed";
            return Task.FromResult(result);
        });
        ReportDataResolveOptions options = new(); options.SetObjectBatch(["A", "B"], batch);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(Model("A", "B"), options));
        Assert.Equal(1, batch.Calls);
    }

    /// <summary>即使提供者忽略取消并返回，也不能发布；下一次解析重新读取。</summary>
    [Fact]
    public async Task CancelledProviderResultIsRejectedAndNextResolveIsFresh()
    {
        using CancellationTokenSource cancel = new(); bool cancelNow = true;
        Batch batch = new((context, _) =>
        {
            if (cancelNow) cancel.Cancel();
            return Task.FromResult<IReadOnlyList<ReportDataTable>>(context.Sources.Select(item => Table(item.Name, 1)).ToArray());
        });
        ReportDataResolveOptions options = new(); options.SetObjectBatch(["A", "B"], batch); ReportDataService service = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ResolveAsync(Model("A", "B"), options, cancel.Token));
        cancelNow = false; Assert.Equal(2, (await service.ResolveAsync(Model("A", "B"), options)).Tables.Count);
        Assert.Equal(2, batch.Calls);
    }

    /// <summary>提供者异常原样传播且不重试；下一次显式准备不保留失败缓存。</summary>
    [Fact]
    public async Task ProviderFailureDoesNotRetryOrPoisonNextCall()
    {
        bool fail = true; InvalidOperationException error = new("测试失败");
        Batch batch = new((context, _) => fail ? throw error : Task.FromResult<IReadOnlyList<ReportDataTable>>([Table("A", 3)]));
        ReportDataResolveOptions options = new(); options.SetObjectBatch(["A"], batch); var report = Model("A"); ReportDataService service = new();
        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync(report, options)));
        Assert.Equal(1, batch.Calls); fail = false;
        Assert.Single((await service.ResolveAsync(report, options)).Tables); Assert.Equal(2, batch.Calls);
    }

    /// <summary>批次对象不能被单源反射成业务字段。</summary>
    [Fact]
    public async Task DirectResolverRejectsBatchMarker()
    {
        Batch batch = new(); ReportDataResolveOptions options = new(); options.SetObjectBatch(["A"], batch);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ObjectDataSourceResolver().ResolveAsync(new() { Name = "A" }, options));
        Assert.Equal(0, batch.Calls);
    }

    /// <summary>全组名称先验证；失败不得部分覆盖旧绑定，也不删除JSON。</summary>
    [Theory]
    [InlineData("blank")]
    [InlineData("duplicate")]
    [InlineData("empty")]
    public void RegistrationValidationIsAtomic(string mode)
    {
        object previous = new(); ReportDataResolveOptions options = new(); options.ObjectSources["A"] = previous; options.InlineJsonSources["A"] = "[]";
        string[] names = mode switch { "blank" => ["A", " "], "duplicate" => ["A", "a"], _ => [] };
        Assert.ThrowsAny<ArgumentException>(() => options.SetObjectBatch(names, new Batch()));
        Assert.Same(previous, options.ObjectSources["A"]); Assert.Single(options.ObjectSources); Assert.Equal("[]", options.InlineJsonSources["A"]);
    }

    /// <summary>启用双绑定在任何批次运行前拒绝，避免前组已经访问宿主。</summary>
    [Fact]
    public async Task DualBindingPreflightRunsBeforeAnyBatch()
    {
        Batch batch = new(); ReportDataResolveOptions options = new(); options.SetObjectBatch(["A", "B"], batch); options.InlineJsonSources["B"] = "[]";
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(Model("A", "B"), options));
        Assert.Equal(0, batch.Calls);
    }

    /// <summary>冻结组成员后不受回调修改绑定影响，后续新Resolve才采用新绑定。</summary>
    [Fact]
    public async Task CallbackCannotSplitTheCurrentBatchByReplacingBinding()
    {
        ReportDataResolveOptions options = new();
        Batch replacement = new();
        Batch original = new((context, _) =>
        {
            options.ObjectSources["B"] = replacement;
            return Task.FromResult<IReadOnlyList<ReportDataTable>>([Table("A", "原批次"), Table("B", "原批次")]);
        });
        options.SetObjectBatch(["A", "B"], original);
        var result = await new ReportDataService().ResolveAsync(Model("A", "B"), options);
        Assert.Equal("原批次", result.Tables.Single(item => item.Name == "B").Rows[0].Get("Value"));
        Assert.Equal(1, original.Calls); Assert.Equal(0, replacement.Calls);
    }

    /// <summary>开始前取消不调用任何提供者。</summary>
    [Fact]
    public async Task AlreadyCancelledCallDoesNotRead()
    {
        Batch batch = new(); ReportDataResolveOptions options = new(); options.SetObjectBatch(["A"], batch);
        using CancellationTokenSource cancel = new(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportDataService().ResolveAsync(Model("A"), options, cancel.Token));
        Assert.Equal(0, batch.Calls);
    }

    /// <summary>真正异步提供者与普通字典/JSON源并存，不改变其他解析器的字段或路径语义。</summary>
    [Fact]
    public async Task AsyncBatchCoexistsWithOrdinarySources()
    {
        ReportDocument report = Model("A", "B", "Plain", "Json");
        report.DataSources[2].Kind = ReportDataSourceKind.Object; report.DataSources[3].Kind = ReportDataSourceKind.Json;
        report.DataSources[3].Query = null;
        Batch batch = new(async (context, token) =>
        {
            await Task.Yield(); token.ThrowIfCancellationRequested();
            return context.Sources.Select(item => Table(item.Name, 3)).ToArray();
        });
        ReportDataResolveOptions options = new(); options.SetObjectBatch(["A", "B"], batch);
        options.ObjectSources["Plain"] = new[] { new Dictionary<string, object?> { ["Code"] = "对象" } };
        options.InlineJsonSources["Json"] = "[{\"Code\":\"JSON\"}]";
        var resolved = await new ReportDataService().ResolveAsync(report, options);
        Assert.Equal(4, resolved.Tables.Count); Assert.Equal(1, batch.Calls);
        Assert.Equal("对象", resolved.Tables.Single(item => item.Name == "Plain").Rows[0].Get("Code"));
        Assert.Equal("JSON", resolved.Tables.Single(item => item.Name == "Json").Rows[0].Get("Code"));
    }

    /// <summary>构造无设备、文件或数据库访问的模板，SQL字符串仅验证不会被执行。</summary>
    private static ReportDocument Model(params string[] names) => new()
    {
        DataSources = names.Select(name => new ReportDataSource
        {
            Name = name, Kind = ReportDataSourceKind.Sql, Source = "secret-source", Query = "secret-query", ConnectionName = "secret-connection",
        }).ToList(),
    };

    /// <summary>构造保持原始CLR字段的内存表。</summary>
    private static ReportDataTable Table(string name, object value) => new(name, [new ReportDataRow(new Dictionary<string, object?> { ["Value"] = value })]);

    /// <summary>可记录调用次数的测试提供者；故意将全部实例判等以验证引用分组。</summary>
    private sealed class Batch(Func<ReportObjectDataBatchContext, CancellationToken, Task<IReadOnlyList<ReportDataTable>>>? resolve = null) : IReportObjectDataBatch
    {
        /// <summary>获取本提供者实际执行次数。</summary>
        public int Calls { get; private set; }
        /// <inheritdoc />
        public Task<IReadOnlyList<ReportDataTable>> ResolveAsync(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            return resolve is null ? Task.FromResult<IReadOnlyList<ReportDataTable>>(context.Sources.Select(item => Table(item.Name, Calls)).ToArray()) : resolve(context, cancellationToken);
        }
        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is Batch;
        /// <inheritdoc />
        public override int GetHashCode() => 1;
    }
}
