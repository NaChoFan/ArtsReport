using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>只看具体类型发现包裹在复杂属性中的集合，不生成虚假表，也不读取空集合首行。</summary>
    [Fact]
    public void ContainerCollectionsAreDiscoveredWithoutReading()
    {
        Probe<ContainerRoot> rows = new([]);
        var graph = ObjectDataGraph.Create(rows, "Orders", maximumDepth: 3);
        var sources = graph.CreateDataSources();
        Assert.Contains(sources, source => source.ReferenceName == "Orders.Care.Lines");
        Assert.Contains(sources, source => source.ReferenceName == "Orders.Care.Other");
        Assert.DoesNotContain(sources, source => source.ReferenceName == "Orders.Care");
        Assert.Equal(0, rows.Reads);
        Assert.All(sources, source => Assert.False(source.Enabled));
        Assert.All(graph.CreateRelations(), edge => Assert.Equal("Orders", edge.ParentDataSourceName));
    }

    /// <summary>字段路径、循环路径和两个启用集合共享本行getter缓存，禁用分支仍不读取。</summary>
    [Fact]
    public async Task ContainerFieldsAndChildBranchesShareOneRowCache()
    {
        ContainerWrapper wrapper = new(); ContainerRoot row = new() { Value = wrapper };
        var graph = ObjectDataGraph.Create(new[] { row }, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders", "Orders.Care.Lines", "Orders.Care.Other");
        var source = model.DataSources.Single(source => source.ReferenceName == "Orders");
        source.Fields.Add(new() { Name = "Caption", Path = "Care.Label" });
        source.Fields.Add(new() { Name = "Again", Path = "Care.Self.Label" });
        var result = await new ReportDataService().ResolveAsync(model, options);
        var projected = Assert.Single(Table(graph, result, "Orders").Rows);
        Assert.Equal("复杂表头", projected.Get("Caption")); Assert.Equal("复杂表头", projected.Get("Again"));
        Assert.Equal(1, row.CareReads); Assert.Equal(1, wrapper.LabelReads); Assert.Equal(1, wrapper.SelfReads);
        Assert.Equal(1, wrapper.LineReads); Assert.Equal(1, wrapper.OtherReads);
        Assert.Equal(1, wrapper.LinesSource.Reads); Assert.Equal(1, wrapper.OtherSource.Reads);
    }

    /// <summary>两个父行引用同一复杂对象也按父行出现关联；同一集合只枚举一次，不混合明细身份。</summary>
    [Fact]
    public async Task SharedContainerKeepsParentOccurrencesSeparate()
    {
        ContainerWrapper wrapper = new(); ContainerRoot first = new() { Name = "甲", Value = wrapper }, second = new() { Name = "乙", Value = wrapper };
        var graph = ObjectDataGraph.Create(new[] { first, second }, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders", "Orders.Care.Lines");
        var result = await new ReportDataService().ResolveAsync(model, options);
        var parents = Table(graph, result, "Orders").Rows; var children = Table(graph, result, "Orders.Care.Lines").Rows;
        Assert.Equal(2, children.Count);
        Assert.Equal(parents[0].Get(ObjectDataGraph.RowIdentityField), children[0].Get(ObjectDataGraph.ParentIdentityField));
        Assert.Equal(parents[1].Get(ObjectDataGraph.RowIdentityField), children[1].Get(ObjectDataGraph.ParentIdentityField));
        Assert.NotEqual(children[0].Get(ObjectDataGraph.RowIdentityField), children[1].Get(ObjectDataGraph.RowIdentityField));
        Assert.Equal(1, first.CareReads); Assert.Equal(1, second.CareReads); Assert.Equal(2, wrapper.LineReads);
        Assert.Equal(1, wrapper.LinesSource.Reads); Assert.Equal(0, wrapper.OtherReads);
    }

    /// <summary>null中间对象就是本父行没有明细，不能复用另一父行的集合。</summary>
    [Fact]
    public async Task NullContainerProducesEmptyChildTables()
    {
        ContainerRoot row = new(); var graph = ObjectDataGraph.Create(new[] { row }, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders", "Orders.Care.Lines", "Orders.Care.Other");
        var result = await new ReportDataService().ResolveAsync(model, options);
        Assert.Equal(3, result.Tables.Count); Assert.Empty(Table(graph, result, "Orders.Care.Lines").Rows);
        Assert.Empty(Table(graph, result, "Orders.Care.Other").Rows); Assert.Equal(1, row.CareReads);
    }

    /// <summary>静态已知路径跨过集合不能伪装普通字段；所有业务读取之前拒绝。</summary>
    [Fact]
    public async Task NestedCollectionFieldFailsBeforeReadingRows()
    {
        ContainerWrapper wrapper = new(); ContainerRoot row = new() { Value = wrapper };
        Probe<ContainerRoot> rows = new([row]); var graph = ObjectDataGraph.Create(rows, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders");
        model.DataSources[0].Fields.Add(new() { Name = "Invalid", Path = "Care.Lines.Price" });
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options));
        Assert.Equal(0, rows.Reads); Assert.Equal(0, row.CareReads); Assert.Equal(0, wrapper.LineReads);
    }

    /// <summary>中间getter触发取消时立即退出，释放根枚举器，不进入子集合或发布半批次。</summary>
    [Fact]
    public async Task ContainerGetterCancellationStopsBeforeChildren()
    {
        using CancellationTokenSource canceled = new(); ContainerWrapper wrapper = new();
        ContainerRoot row = new() { Value = wrapper, AfterRead = canceled.Cancel }; Probe<ContainerRoot> rows = new([row]);
        var graph = ObjectDataGraph.Create(rows, "Orders", maximumDepth: 3); var (model, options) = Bind(graph, "Orders.Care.Lines");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportDataService().ResolveAsync(model, options, canceled.Token));
        Assert.Equal(1, rows.Disposals); Assert.Equal(0, wrapper.LineReads); Assert.Equal(0, wrapper.LinesSource.Reads);
    }

    /// <summary>没有集合的复杂类型循环也受元数据路径预算限制，不能指数递归耗尽资源。</summary>
    [Fact]
    public void BranchingContainersHaveMetadataBudget()
    {
        Probe<ContainerBinary> rows = new([]);
        Assert.Throws<ReportDataSourceException>(() => ObjectDataGraph.Create(rows, "Orders", maximumDepth: 16));
        Assert.Equal(0, rows.Reads);
    }

    /// <summary>复杂分支和字段都禁用时不读包装对象；不为元数据发现引入运行查询。</summary>
    [Fact]
    public async Task DisabledContainerBranchDoesNotReadGetter()
    {
        ContainerRoot row = new() { Value = new(), AfterRead = () => throw new InvalidOperationException("禁用容器不读") };
        var graph = ObjectDataGraph.Create(new[] { row }, "Orders", maximumDepth: 3); var (model, options) = Bind(graph, "Orders");
        model.DataSources[0].Fields.Single(field => field.Name == "Care").Enabled = false;
        await new ReportDataService().ResolveAsync(model, options); Assert.Equal(0, row.CareReads);
    }

    /// <summary>深层关系失效仍须在父行读取前拒绝，而不是回退所有明细。</summary>
    [Fact]
    public async Task BrokenContainerRelationFailsBeforeReading()
    {
        Probe<ContainerRoot> rows = new([new() { Value = new() }]); var graph = ObjectDataGraph.Create(rows, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders", "Orders.Care.Lines"); model.DataRelations.Clear();
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options)); Assert.Equal(0, rows.Reads);
    }

    /// <summary>Nullable复杂结构属性按实际装箱值访问，null与有值均不生成虚假父表。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NullableStructContainerUsesUnderlyingMembers(bool present)
    {
        var graph = ObjectDataGraph.Create(new[] { new StructContainerRoot { Care = present ? new StructContainer() : null } }, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders.Care.Lines"); var result = await new ReportDataService().ResolveAsync(model, options);
        var rows = Table(graph, result, "Orders.Care.Lines").Rows;
        if (present) Assert.Equal(9m, Assert.Single(rows).Get("Value")); else Assert.Empty(rows);
    }

    /// <summary>缓存不跨批次；宿主替换包装对象后下一次解析读取新明细，旧标量快照保持。</summary>
    [Fact]
    public async Task ReplacingContainerReadsFreshNextBatch()
    {
        ContainerRoot row = new() { Value = new() }; var graph = ObjectDataGraph.Create(new[] { row }, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders.Care.Lines"); ReportDataService service = new();
        var first = await service.ResolveAsync(model, options);
        row.Value = new() { LinesSource = new([new() { Price = 77.25m }]) };
        var second = await service.ResolveAsync(model, options);
        Assert.Equal(12.5m, Assert.Single(Table(graph, first, "Orders.Care.Lines").Rows).Get("Price"));
        Assert.Equal(77.25m, Assert.Single(Table(graph, second, "Orders.Care.Lines").Rows).Get("Price")); Assert.Equal(2, row.CareReads);
    }

    /// <summary>包装getter错误保留原始异常并释放根枚举器，不能把它当作空明细成功返回。</summary>
    [Fact]
    public async Task ContainerGetterFailureDoesNotPublishPartialRows()
    {
        ContainerWrapper wrapper = new(); ContainerRoot row = new() { Value = wrapper, AfterRead = () => throw new InvalidOperationException("受控业务失败") };
        Probe<ContainerRoot> rows = new([row]); var graph = ObjectDataGraph.Create(rows, "Orders", maximumDepth: 3);
        var (model, options) = Bind(graph, "Orders.Care.Lines");
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options));
        Assert.IsType<InvalidOperationException>(error.InnerException); Assert.Equal(1, rows.Disposals); Assert.Equal(0, wrapper.LineReads);
    }

    /// <summary>三格式模板保存深层路径后低初始层级仍发现；真实布局按父行关联，不要求宿主提前拍平。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task RegisterDataKeepsContainerPathInSavedTemplate(string format)
    {
        const string template = """
        {"dataSources":[{"name":"Header","referenceName":"Clinic.Orders","enabled":true},
          {"name":"Details","referenceName":"Clinic.Orders.Care.Lines","enabled":true}],
         "pages":[{"bands":[
          {"name":"Master","kind":"Data","dataSourceName":"Header","height":8,"components":[{"$type":"text","width":65,"height":6,"expression":"[Fields.Name]"}]},
          {"name":"Detail","kind":"Data","dataSourceName":"Details","parentBandName":"Master","height":8,"components":[{"$type":"text","width":45,"height":6,"expression":"[Fields.Price]"}]}]}]}
        """;
        using Report seed = await Report.FromStringAsync(template);
        using Report report = await Report.FromStringAsync(await seed.SaveToStringAsync("seed." + format), "seed." + format);
        ContainerWrapper wrapper = new(); ContainerRoot first = new() { Name = "合成挂号0012", Value = wrapper }, second = new() { Name = "合成挂号0013" };
        Probe<ContainerRoot> rows = new([first, second]);
        report.RegisterData(rows, "Clinic.Orders", maxNestingLevel: 1);
        Assert.Equal(0, rows.Reads); Assert.Equal(0, first.CareReads);
        var layout = await report.PrepareAsync();
        Assert.Equal(new[] { "合成挂号0012", "12.5", "合成挂号0013" }, layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.Contains("0012", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
        Assert.Equal(1, rows.Reads); Assert.Equal(1, first.CareReads); Assert.Equal(1, second.CareReads); Assert.Equal(0, wrapper.OtherReads);
        byte[] frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync());
        editor.Document.DataSources.Single(source => source.Name == "Header").Name = "新主表";
        editor.Document.Pages[0].Bands[0].DataSourceName = "新主表";
        foreach (var edge in editor.Document.DataRelations.Where(edge => edge.ParentDataSourceName == "Header")) edge.ParentDataSourceName = "新主表";
        await report.LoadFromStringAsync(await editor.SaveToStringAsync("renamed." + format), "renamed." + format);
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content); Assert.Equal(1, rows.Reads);
        report.RegisterJsonData("新主表", "[]");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync()); Assert.Equal(1, rows.Reads);
        Probe<ContainerRoot> fresh = new([new() { Name = "恢复新图", Value = new() }]);
        report.RegisterData(fresh, "Clinic.Orders", maxNestingLevel: 1);
        await report.PrepareAsync(); Assert.Equal(1, fresh.Reads); Assert.Equal(1, rows.Reads);
    }

    /// <summary>复杂对象包裹的合成表头。</summary>
    private sealed class ContainerRoot
    {
        internal ContainerWrapper? Value; internal int CareReads; internal Action? AfterRead;
        /// <summary>表头名称。</summary>
        public string Name { get; init; } = "";
        /// <summary>仅在需要的本行读取，不在发现时执行。</summary>
        public ContainerWrapper? Care { get { CareReads++; AfterRead?.Invoke(); return Value; } }
    }

    /// <summary>多个分支共享一个复杂对象，只启用所需集合。</summary>
    private sealed class ContainerWrapper
    {
        internal Probe<Line> LinesSource = new([new() { Price = 12.5m }]);
        internal Probe<decimal> OtherSource = new([7m]);
        internal int LabelReads, SelfReads, LineReads, OtherReads;
        /// <summary>字段路径读取的标量。</summary>
        public string Label { get { LabelReads++; return "复杂表头"; } }
        /// <summary>同一行的循环字段路径。</summary>
        public ContainerWrapper Self { get { SelfReads++; return this; } }
        /// <summary>被包裹的业务明细集合。</summary>
        public IEnumerable<Line> Lines { get { LineReads++; return LinesSource; } }
        /// <summary>另一条可禁用集合分支。</summary>
        public IEnumerable<decimal> Other { get { OtherReads++; return OtherSource; } }
    }

    /// <summary>无集合的指数分支元数据样本；getter永远不应被调用。</summary>
    private sealed class ContainerBinary
    {
        /// <summary>左分支。</summary>
        public ContainerBinary Left => throw new InvalidOperationException("不读getter");
        /// <summary>右分支。</summary>
        public ContainerBinary Right => throw new InvalidOperationException("不读getter");
    }

    /// <summary>可空复杂结构属性的宿主。</summary>
    private sealed class StructContainerRoot
    {
        /// <summary>装箱规则不同于普通可空标量的复杂结构。</summary>
        public StructContainer? Care { get; init; }
    }

    /// <summary>包装一个直接集合的合成值类型。</summary>
    private readonly struct StructContainer
    {
        /// <summary>通过类型元数据访问，不能对Nullable包装器反射HasValue/Value。</summary>
        public IEnumerable<decimal> Lines => new[] { 9m };
    }
}
