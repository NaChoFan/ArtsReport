using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>选择性根投影复用已有路径/循环缓存，不读无关getter，也不重复读回到根的成员。</summary>
    [Fact]
    public async Task SelectedPathsReuseRootGetterCache()
    {
        PathHost host = new(); var graph = ObjectDataGraph.Create(new[] { host }, "Rows"); var (model, options) = Bind(graph, "Rows");
        foreach (var field in model.DataSources[0].Fields) field.Enabled = false;
        model.DataSources[0].Fields.Add(new() { Name = "First", Path = "Self.Value" });
        model.DataSources[0].Fields.Add(new() { Name = "Again", Path = "Self.Self.Value" });
        var row = Assert.Single(Table(graph, await new ReportDataService().ResolveAsync(model, options), "Rows").Rows);
        Assert.Equal(12.5m, row.Get("First")); Assert.Equal(12.5m, row.Get("Again"));
        Assert.Equal(1, host.SelfReads); Assert.Equal(1, host.ValueReads); Assert.Equal(0, host.HiddenReads);
    }

    /// <summary>集合路径不能被当作普通对象字段读取，更不能触发禁用集合getter。</summary>
    [Fact]
    public async Task CollectionFieldPathIsRejectedBeforeEnumeration()
    {
        Probe<Parent> rows = new([new()]); var graph = ObjectDataGraph.Create(rows, "Rows"); var (model, options) = Bind(graph, "Rows");
        model.DataSources[0].Fields.Add(new() { Name = "Bad", Path = "Lines.Price" });
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options)); Assert.Equal(0, rows.Reads);
    }

    /// <summary>显式有界类型循环不会无限发现/枚举，各层仍用不同出现身份。</summary>
    [Fact]
    public async Task RecursiveTypeAndValueCycleIsBoundedByPlan()
    {
        Recursive host = new(); host.Children = [host]; var graph = ObjectDataGraph.Create(new[] { host }, "Rows", maximumDepth: 3);
        var (model, options) = Bind(graph, "Rows", "Rows.Children", "Rows.Children.Children");
        var result = await new ReportDataService().ResolveAsync(model, options);
        Assert.Equal(3, result.Tables.Count); Assert.All(result.Tables, table => Assert.Single(table.Rows));
        Assert.Equal(Table(graph, result, "Rows").Rows[0].Get(ObjectDataGraph.RowIdentityField), Table(graph, result, "Rows.Children").Rows[0].Get(ObjectDataGraph.ParentIdentityField));
    }

    /// <summary>发现层级不等于允许忽略已有请求路径；未知子源必须在读取前拒绝。</summary>
    [Fact]
    public async Task RequestedPathBeyondPlanIsNotSilentlyTruncated()
    {
        Probe<Parent> rows = new([]); var graph = ObjectDataGraph.Create(rows, "Rows", maximumDepth: 1); var (model, options) = Bind(graph, "Rows");
        model.DataSources.Add(new() { Name = "Rows.Lines" }); options.ObjectSources["Rows.Lines"] = graph;
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options)); Assert.Equal(0, rows.Reads);
    }

    /// <summary>声明深度和行预算必须有效，不能偷偷纠正为成功的浅层图。</summary>
    [Theory]
    [InlineData(0, 10)]
    [InlineData(17, 10)]
    [InlineData(2, 0)]
    public void InvalidBudgetsAreRejected(int depth, int rows) => Assert.Throws<ArgumentOutOfRangeException>(() => ObjectDataGraph.Create(Array.Empty<Parent>(), "Rows", depth, rows));

    /// <summary>宽类型循环在发现阶段受节点预算限制，不需枚举首行才报错。</summary>
    [Fact]
    public void BranchingTypeDiscoveryHasNodeBudget()
    {
        Probe<Binary> rows = new([]); Assert.Throws<ReportDataSourceException>(() => ObjectDataGraph.Create(rows, "Rows", maximumDepth: 16)); Assert.Equal(0, rows.Reads);
    }

    /// <summary>测试循环路径及禁用字段的业务宿主。</summary>
    private sealed class PathHost
    {
        internal int SelfReads, ValueReads, HiddenReads;
        /// <summary>回到根对象的显式循环。</summary>
        public PathHost Self { get { SelfReads++; return this; } }
        /// <summary>两条路径共享的成员，只能读取一次。</summary>
        public decimal Value { get { ValueReads++; return 12.5m; } }
        /// <summary>未选中字段不能读取。</summary>
        public string Hidden { get { HiddenReads++; throw new InvalidOperationException("禁用字段不读"); } }
    }

    /// <summary>有界递归类型与循环引用样本。</summary>
    private sealed class Recursive
    {
        /// <summary>可指回本对象的递归子集合。</summary>
        public IEnumerable<Recursive> Children { get; set; } = [];
    }

    /// <summary>用于发现节点数量限制的二叉类型结构，属性本身不执行。</summary>
    private sealed class Binary
    {
        /// <summary>左侧类型分支，发现时不得读取。</summary>
        public IEnumerable<Binary> Left => throw new InvalidOperationException("不能读getter");
        /// <summary>右侧类型分支，发现时不得读取。</summary>
        public IEnumerable<Binary> Right => throw new InvalidOperationException("不能读getter");
    }
}
