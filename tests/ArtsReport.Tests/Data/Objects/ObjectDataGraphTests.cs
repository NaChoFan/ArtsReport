using System.Collections;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Data.Objects;

/// <summary>自动对象图的单批遍历、逐次行身份、分支隔离及正式布局链路；全部离线。</summary>
public sealed partial class ObjectDataGraphTests
{
    /// <summary>类型发现不枚举强类型空根、不读业务getter；返回定义默认禁用且相互独立。</summary>
    [Fact]
    public void DiscoveryIsDeferredAndReturnsIndependentDisabledSchema()
    {
        Probe<Parent> root = new([]); var graph = ObjectDataGraph.Create(root, "Orders");
        Assert.Equal(0, root.Reads);
        var first = graph.CreateDataSources(); Assert.Equal(new[] { "Orders", "Orders.Lines", "Orders.Lines.Tags", "Orders.Unused" }, first.Select(source => source.ReferenceName));
        Assert.All(first, source => Assert.False(source.Enabled));
        Assert.DoesNotContain(first[0].Fields, field => field.Name == "Lines" || field.Name == "Unused");
        first[0].Fields[0].DataType = "Changed"; Assert.DoesNotContain(graph.CreateDataSources()[0].Fields, field => field.DataType == "Changed");
    }

    /// <summary>同一父对象出现两次也有两个父身份；同一子序列只枚举一次但生成两组正确归属的子行。</summary>
    [Fact]
    public async Task RepeatedObjectOccurrencesKeepSeparateIdentities()
    {
        var tags = new Probe<decimal?>([null, 12.5m]); var lines = new Probe<Line>([new() { Price = 4m, Tags = tags }]);
        Parent shared = new() { Name = "重复主单", Lines = lines };
        var root = new Probe<Parent>([shared, shared]); var graph = ObjectDataGraph.Create(root, "Orders");
        var (model, options) = Bind(graph, "Orders", "Orders.Lines", "Orders.Lines.Tags");
        var result = await new ReportDataService().ResolveAsync(model, options);
        var parents = Table(graph, result, "Orders"); var children = Table(graph, result, "Orders.Lines"); var leaves = Table(graph, result, "Orders.Lines.Tags");
        Assert.Equal(1, root.Reads); Assert.Equal(1, lines.Reads); Assert.Equal(1, tags.Reads); Assert.Equal(2, shared.LineReads); Assert.Equal(0, shared.UnusedReads);
        Assert.Equal(2, parents.Rows.Count); Assert.Equal(2, children.Rows.Count); Assert.Equal(4, leaves.Rows.Count);
        Assert.NotEqual(parents.Rows[0].Get(ObjectDataGraph.RowIdentityField), parents.Rows[1].Get(ObjectDataGraph.RowIdentityField));
        for (int index = 0; index < 2; index++)
        {
            Assert.Equal(parents.Rows[index].Get(ObjectDataGraph.RowIdentityField), children.Rows[index].Get(ObjectDataGraph.ParentIdentityField));
            Assert.Equal(children.Rows[index].Get(ObjectDataGraph.RowIdentityField), leaves.Rows[index * 2].Get(ObjectDataGraph.ParentIdentityField));
            Assert.Null(leaves.Rows[index * 2].Get("Value")); Assert.Equal(12.5m, leaves.Rows[index * 2 + 1].Get("Value"));
        }
    }

    /// <summary>禁用祖先可以只作内部关联；不发布父表、不调用父字段getter或禁用兄弟集合。</summary>
    [Fact]
    public async Task DisabledAncestorIsInternalOnly()
    {
        Parent parent = new() { FailName = true, Lines = [new() { Price = 7m }] };
        var graph = ObjectDataGraph.Create(new[] { parent }, "Orders"); var (model, options) = Bind(graph, "Orders.Lines");
        var result = await new ReportDataService().ResolveAsync(model, options);
        Assert.Equal(graph.GetDataSourceName("Orders.Lines"), Assert.Single(result.Tables).Name); Assert.Equal(7m, result.Tables.Single().Rows[0].Get("Price"));
        Assert.Equal(0, parent.NameReads); Assert.Equal(0, parent.UnusedReads); Assert.Equal(1, parent.LineReads);
    }

    /// <summary>每次Resolve重读新数据，前一次行保持独立；子序列缓存不跨解析。</summary>
    [Fact]
    public async Task RepeatedResolveUsesFreshRows()
    {
        Line line = new() { Price = 1m }; Probe<Line> lines = new([line], singleUse: false); Parent parent = new() { Name = "第一次", Lines = lines };
        Probe<Parent> root = new([parent], singleUse: false); var graph = ObjectDataGraph.Create(root, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines");
        ReportDataService service = new(); var first = await service.ResolveAsync(model, options); line.Price = 2m; parent.Name = "第二次";
        var second = await service.ResolveAsync(model, options);
        Assert.Equal(1m, Table(graph, first, "Orders.Lines").Rows[0].Get("Price")); Assert.Equal(2m, Table(graph, second, "Orders.Lines").Rows[0].Get("Price"));
        Assert.Equal(2, root.Reads); Assert.Equal(2, lines.Reads); Assert.Equal(2, root.Disposals); Assert.Equal(2, lines.Disposals);
    }

    /// <summary>两个无自然键主行通过生成键进入正式主从布局，各自只显示自己的明细，父字段也可导航。</summary>
    [Fact]
    public async Task GeneratedIdentityDrivesLayoutWithoutNaturalKeys()
    {
        Parent[] rows = [new() { Name = "甲单", Lines = [new() { Price = 11m }] }, new() { Name = "乙单", Lines = [new() { Price = 22m }] }];
        var graph = ObjectDataGraph.Create(rows, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines");
        string relation = model.DataRelations.Single(item => item.ChildDataSourceName == graph.GetDataSourceName("Orders.Lines")).Name;
        model.Pages = [new() { Bands = [
            new() { Name = "Master", DataSourceName = "Orders", Height = 8, Components = [new TextObject { Width = 70, Height = 6, Expression = "[Fields.Name]" }] },
            new() { Name = "Detail", DataSourceName = graph.GetDataSourceName("Orders.Lines"), ParentBandName = "Master", RelationName = relation, Height = 8,
                Components = [new TextObject { Width = 70, Height = 6, Expression = "[Fields.Price]" }, new TextObject { Left = 75, Width = 70, Height = 6, Expression = "[Fields.Orders.Name]" }] },
        ] }];
        var context = await new ReportDataService().ResolveAsync(model, options); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(model, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(new[] { "甲单", "11", "甲单", "乙单", "22", "乙单" }, layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
    }

    /// <summary>装配Data层模型和显式组绑定，不通过门面伪装已完成商业层级重载。</summary>
    private static (ReportDocument Model, ReportDataResolveOptions Options) Bind(ObjectDataGraph graph, params string[] enabled)
    {
        ReportDocument model = new() { DataSources = graph.CreateDataSources().ToList(), DataRelations = graph.CreateRelations().ToList() };
        foreach (var source in model.DataSources) source.Enabled = enabled.Contains(source.ReferenceName!) || enabled.Contains(source.Name);
        ReportDataResolveOptions options = new(); options.SetObjectBatch(model.DataSources.Select(source => source.Name), graph); return (model, options);
    }

    /// <summary>读取指定正式运行表。</summary>
    private static ReportDataTable Table(ObjectDataGraph graph, ReportExecutionContext context, string name) => context.Tables.Single(table => table.Name == graph.GetDataSourceName(name));

    /// <summary>不包含自然键的测试主单，内部计数不参与业务字段发现。</summary>
    private sealed class Parent
    {
        private string _name = "主单"; private IEnumerable<Line>? _lines = [];
        internal int NameReads, LineReads, UnusedReads; internal bool FailName;
        /// <summary>主单名称及读取计数，禁用祖先时不得调用。</summary>
        public string Name { get { NameReads++; if (FailName) throw new InvalidOperationException("父字段不应读取"); return _name; } set => _name = value; }
        /// <summary>需要的明细集合及读取计数。</summary>
        public IEnumerable<Line>? Lines { get { LineReads++; return _lines; } set => _lines = value; }
        /// <summary>禁用兄弟分支，任何读取都立即失败。</summary>
        public IEnumerable<int> Unused { get { UnusedReads++; throw new InvalidOperationException("禁用分支不应读取"); } }
    }

    /// <summary>明细行金额和可空标量子集合。</summary>
    private sealed class Line
    {
        /// <summary>保留Decimal金额。</summary>
        public decimal Price { get; set; }
        /// <summary>保留DateTime供真实XLSX类型验证。</summary>
        public DateTime CreatedAt { get; set; }
        /// <summary>第三层可空标量序列。</summary>
        public IEnumerable<decimal?>? Tags { get; set; } = [];
    }

    /// <summary>记录实际枚举与finally释放，默认第二次枚举立即失败。</summary>
    private sealed class Probe<T>(IEnumerable<T> rows, bool singleUse = true) : IEnumerable<T>
    {
        internal int Reads, Disposals;
        /// <summary>进入时计数并在正常/失败/取消时记录迭代器释放。</summary>
        public IEnumerator<T> GetEnumerator()
        {
            if (++Reads > 1 && singleUse) throw new InvalidOperationException("不能重复枚举");
            try { foreach (T row in rows) yield return row; } finally { Disposals++; }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
