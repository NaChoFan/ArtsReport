using System.Collections;
using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>任何所需图边失效都在业务枚举前拒绝，不能退回全部明细。</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("disabled")]
    [InlineData("columns")]
    [InlineData("endpoint")]
    [InlineData("duplicate")]
    public async Task BrokenGraphRelationFailsBeforeReading(string mode)
    {
        Probe<Parent> rows = new([new()]); var graph = ObjectDataGraph.Create(rows, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines");
        var relation = model.DataRelations.Single(item => item.ChildDataSourceName == graph.GetDataSourceName("Orders.Lines"));
        switch (mode)
        {
            case "missing": model.DataRelations.Remove(relation); break;
            case "disabled": relation.Enabled = false; break;
            case "columns": relation.ParentColumns = "Name"; break;
            case "endpoint": relation.ChildDataSourceName = "Orders.Unused"; break;
            case "duplicate": model.DataRelations.Add(graph.CreateRelations().Single(item => item.ChildDataSourceName == graph.GetDataSourceName("Orders.Lines"))); break;
        }
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options)); Assert.Equal(0, rows.Reads);
    }

    /// <summary>根被覆盖/删除或解除注册时，旧子图不得重读旧根或先执行模板SQL。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("object")]
    [InlineData("removed")]
    [InlineData("sql-fallback")]
    public async Task ReplacedAncestorFailsBeforeAnySqlOrOldRows(string mode)
    {
        Probe<Parent> rows = new([new()]); var graph = ObjectDataGraph.Create(rows, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines");
        options.ObjectSources.Remove("Orders"); int connections = 0;
        options.CreateDbConnection = _ => { connections++; throw new InvalidOperationException("不得执行模板SQL"); };
        switch (mode)
        {
            case "json": options.InlineJsonSources["Orders"] = "[]"; break;
            case "object": options.ObjectSources["Orders"] = new[] { new { Name = "其他父表" } }; break;
            case "removed": model.DataSources.RemoveAt(0); break;
            case "sql-fallback": model.DataSources[0].Kind = ReportDataSourceKind.Sql; model.DataSources[0].Query = "must-not-run"; break;
        }
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options)); Assert.Equal(0, rows.Reads); Assert.Equal(0, connections);
    }

    /// <summary>身份元数据必须保留且不被计算/错误类型/路径/重复或业务保留名覆盖，连禁用字段也检查。</summary>
    [Theory]
    [InlineData("expression")]
    [InlineData("type")]
    [InlineData("path")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("foreign-reserved")]
    public async Task IdentityMetadataCannotBeOverwritten(string mode)
    {
        Probe<Parent> rows = new([]); var graph = ObjectDataGraph.Create(rows, "Orders"); var (model, options) = Bind(graph, "Orders"); var fields = model.DataSources[0].Fields;
        var key = fields.Single(field => field.Name == ObjectDataGraph.RowIdentityField);
        switch (mode)
        {
            case "expression": key.Expression = "1"; break;
            case "type": key.DataType = "String"; break;
            case "path": fields.Add(new() { Name = "Alias", Path = ObjectDataGraph.RowIdentityField }); break;
            case "missing": fields.Remove(key); break;
            case "duplicate": fields.Add(new() { Name = key.Name, DataType = "System.Int64" }); break;
            case "foreign-reserved": fields.Add(new() { Name = "__ArtsReportCustom", Enabled = false }); break;
        }
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options)); Assert.Equal(0, rows.Reads);
    }

    /// <summary>空根和null子集合是真正空表，不以缺表掩盖错误。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyRootAndNullCollectionsProduceNamedEmptyTables(bool nullChild)
    {
        Probe<Parent> rows = new(nullChild ? [new() { Lines = null }] : []); var graph = ObjectDataGraph.Create(rows, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines", "Orders.Lines.Tags");
        var result = await new ReportDataService().ResolveAsync(model, options); Assert.Equal(3, result.Tables.Count);
        Assert.Empty(Table(graph, result, "Orders.Lines").Rows); Assert.Empty(Table(graph, result, "Orders.Lines.Tags").Rows); Assert.Equal(nullChild ? 1 : 0, Table(graph, result, "Orders").Rows.Count);
    }

    /// <summary>超限按失败处理而不是截断成功，根与子枚举器都释放。</summary>
    [Fact]
    public async Task RowLimitFailsAndDisposesActiveEnumerators()
    {
        Probe<Line> children = new([new(), new()]); Probe<Parent> root = new([new() { Lines = children }]);
        var graph = ObjectDataGraph.Create(root, "Orders", maximumRows: 2); var (model, options) = Bind(graph, "Orders", "Orders.Lines");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(model, options));
        Assert.Equal(1, root.Disposals); Assert.Equal(1, children.Disposals);
    }

    /// <summary>取消在嵌套枚举期间也向外传播，释放所有已打开枚举器，不返回已读取的半批结果。</summary>
    [Fact]
    public async Task CancellationDisposesRootAndChild()
    {
        using CancellationTokenSource cancel = new(); Probe<Line> children = new(CancelRows()); Probe<Parent> root = new([new() { Lines = children }]);
        var graph = ObjectDataGraph.Create(root, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportDataService().ResolveAsync(model, options, cancel.Token));
        Assert.Equal(1, root.Disposals); Assert.Equal(1, children.Disposals);
        IEnumerable<Line> CancelRows() { yield return new(); cancel.Cancel(); yield return new(); }
    }

    /// <summary>子序列中途失败不会把前缀缓存在注册对象，下一次显式解析重新读取。</summary>
    [Fact]
    public async Task FailedCollectionDoesNotPoisonNextResolve()
    {
        bool fail = true; Probe<Line> children = new(FailingRows(), singleUse: false); Probe<Parent> root = new([new() { Lines = children }], singleUse: false);
        var graph = ObjectDataGraph.Create(root, "Orders"); var (model, options) = Bind(graph, "Orders", "Orders.Lines"); ReportDataService service = new();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync(model, options));
        fail = false; Assert.Equal(2, Table(graph, await service.ResolveAsync(model, options), "Orders.Lines").Rows.Count);
        Assert.Equal(2, root.Reads); Assert.Equal(2, children.Reads); Assert.Equal(2, root.Disposals); Assert.Equal(2, children.Disposals);
        IEnumerable<Line> FailingRows() { yield return new(); if (fail) throw new InvalidOperationException("中途失败"); yield return new(); }
    }

    /// <summary>未知行类型不通过首行猜测，也不反射保留域冲突属性。</summary>
    [Fact]
    public void UnknownAndReservedTypesAreRejectedBeforeEnumeration()
    {
        Assert.Throws<ReportDataSourceException>(() => ObjectDataGraph.Create(new ArrayList(), "Rows"));
        Assert.Throws<ReportDataSourceException>(() => ObjectDataGraph.Create(new object[] { new Parent() }, "Rows"));
        Assert.Throws<ReportDataSourceException>(() => ObjectDataGraph.Create(new Dictionary<string, object?>(), "Rows"));
        Probe<ReservedRow> rows = new([]); Assert.Throws<ReportDataSourceException>(() => ObjectDataGraph.Create(rows, "Rows")); Assert.Equal(0, rows.Reads);
    }

    /// <summary>测试类型故意声明保留属性。</summary>
    private sealed class ReservedRow
    {
        /// <summary>故意与生成身份冲突，必须在发现阶段拒绝。</summary>
        public long __ArtsReportRowId => throw new InvalidOperationException("注册不能读取");
    }
}
