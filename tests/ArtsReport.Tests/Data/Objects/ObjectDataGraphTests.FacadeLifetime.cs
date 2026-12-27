using System.Collections;
using System.Data;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>所有常用根绑定覆盖入口都使旧后代退役，必须先失败，不能读取旧根/子或模板SQL；完整重注册可以恢复。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("objects")]
    [InlineData("projection")]
    [InlineData("table")]
    [InlineData("view")]
    [InlineData("dataset")]
    public async Task ReplacingFacadeRootRetiresOldDescendants(string mode)
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> old = new([new() { Name = "旧图" }]); report.RegisterObjectGraph(old, "Clinic.Orders");
        DataTable table = new("Orders"); table.Columns.Add("Name"); table.Rows.Add("新行");
        switch (mode)
        {
            case "json": report.RegisterJsonData("Header", "[{\"Name\":\"新行\"}]"); break;
            case "objects": report.RegisterData((IEnumerable)new[] { new { Name = "新行" } }, "Header"); break;
            case "projection": report.RegisterData("Header", new[] { 1 }, _ => new Dictionary<string, object?> { ["Name"] = "新行" }); break;
            case "table": report.RegisterData(table, "Clinic.Orders"); break;
            case "view": report.RegisterData(table.DefaultView, "Clinic.Orders"); break;
            case "dataset": DataSet set = new(); set.Tables.Add(table); report.RegisterData(set, "Clinic"); break;
        }
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync()); Assert.Contains("退役", error.Message); Assert.Equal(0, old.Reads); Assert.False(report.IsPrepared);
        Probe<Parent> fresh = new([new() { Name = "恢复新图", Lines = [new() { Price = 8m }] }]); report.RegisterObjectGraph(fresh, "Clinic.Orders");
        string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content); Assert.Contains("恢复新图", csv); Assert.Contains("8", csv); Assert.Equal(1, fresh.Reads); Assert.Equal(0, old.Reads);
    }

    /// <summary>子源覆盖使孙源失效，父图仍能工作；禁用退役孙源后不再读取旧子集合。</summary>
    [Fact]
    public async Task ReplacingChildRetiresGrandchildWithoutReadingOldBranch()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Parent parent = new() { Name = "仍有效父行", Lines = [new() { Price = 1m }] }; Probe<Parent> root = new([parent]);
        report.RegisterObjectGraph(root, "Clinic.Orders"); report.Document.DataSources.Single(source => source.Name == "Tags").Enabled = true;
        report.RegisterJsonData("Details", "[]");
        Assert.Contains("退役", (await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync())).Message); Assert.Equal(0, root.Reads);
        report.Document.DataSources.Single(source => source.Name == "Tags").Enabled = false;
        report.Document.DataRelations.Single(edge => edge.ChildDataSourceName == "Details").Enabled = false;
        string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content); Assert.Contains("仍有效父行", csv); Assert.Equal(1, root.Reads); Assert.Equal(0, parent.LineReads);
    }

    /// <summary>直接改掉全部源名或新增未注册的SQL图路径也必须在任何旧数据读取前拒绝。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualTemplateChangesCannotBypassGraphProtection(bool addUnknown)
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([]); report.RegisterObjectGraph(root, "Clinic.Orders");
        if (addUnknown) report.Document.DataSources.Add(new() { Name = "Unexpected", ReferenceName = "Clinic.Orders.Unknown", Kind = ReportDataSourceKind.Sql, Query = "must-not-run" });
        else foreach (var source in report.Document.DataSources) source.Name += "Changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync()); Assert.Equal(0, root.Reads);
    }

    /// <summary>注册后改回空键自然关系不得混单；运行时带身份校验先于业务读取。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RuntimeBandTamperingFailsBeforeRows(bool explicitKeys)
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([]); report.RegisterObjectGraph(root, "Clinic.Orders"); var band = report.Document.Pages[0].Bands[1];
        if (explicitKeys) { band.ParentKeyExpression = "NullKey"; band.DetailKeyExpression = "NullKey"; }
        else { report.Document.DataRelations.Add(new() { Name = "Legacy", ParentDataSourceName = "Header", ChildDataSourceName = "Details", ParentColumns = "NullKey", ChildColumns = "NullKey" }); band.RelationName = "Legacy"; }
        await Assert.ThrowsAsync<ArgumentException>(() => report.PrepareAsync()); Assert.Equal(0, root.Reads);
    }

    /// <summary>身份一致的已保存模板切换继续使用绑定；改名加载失败保留原模板/冻结结果，Clear后可加载和重新注册。</summary>
    [Fact]
    public async Task TemplateLoadClearAndFailedLoadKeepExplicitGraphLifecycle()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([new() { Name = "保留绑定" }], singleUse: false); report.RegisterObjectGraph(root, "Clinic.Orders"); await report.PrepareAsync();
        string saved = await report.SaveToStringAsync(); await report.LoadFromStringAsync(saved); await report.PrepareAsync(); Assert.Equal(2, root.Reads);
        ReportDocument previous = report.Document; string changed = saved.Replace("\"Clinic.Orders.Lines\"", "\"Clinic.Orders\"");
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadFromStringAsync(changed)); Assert.Same(previous, report.Document); Assert.True(report.IsPrepared);
        Assert.Contains("保留绑定", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content)); Assert.Equal(2, root.Reads);
        report.Clear(); await report.LoadFromStringAsync(GraphSeed); Probe<Parent> next = new([new() { Name = "清空后新绑定" }]); report.RegisterObjectGraph(next, "Clinic.Orders");
        Assert.Contains("清空后新绑定", Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content)); Assert.Equal(1, next.Reads); Assert.Equal(2, root.Reads);
    }

    /// <summary>注册预算/跨域预检失败不增删其他域，新域的源默认禁用。</summary>
    [Fact]
    public async Task GraphDomainsRemainIndependentAndOverlapsFailAtomically()
    {
        using Report report = await Report.FromStringAsync("{}"); Probe<Parent> first = new([]); report.RegisterObjectGraph(first, "Orders", 2);
        int sources = report.Document.DataSources.Count; Probe<Parent> second = new([]);
        Assert.Throws<ArgumentException>(() => report.RegisterObjectGraph(second, "Orders.Lines")); Assert.Equal(sources, report.Document.DataSources.Count); Assert.Equal(0, second.Reads);
        report.RegisterObjectGraph(second, "Orders2", 2); Assert.All(report.Document.DataSources, source => Assert.False(source.Enabled));
        await report.PrepareAsync(); Assert.Equal(0, first.Reads); Assert.Equal(0, second.Reads);
    }

    /// <summary>Clear/静止Dispose不枚举或Dispose宿主序列，已释放实例拒绝继续注册。</summary>
    [Fact]
    public async Task ClearingAndDisposingDoNotTakeOwnershipOfHostSequence()
    {
        Report report = await Report.FromStringAsync(GraphSeed); DisposableSequence<Parent> first = new([new()]);
        report.RegisterObjectGraph(first, "Clinic.Orders"); report.Clear(); Assert.Equal(0, first.Reads); Assert.Equal(0, first.Disposals);
        await report.LoadFromStringAsync(GraphSeed); DisposableSequence<Parent> second = new([new()]); report.RegisterObjectGraph(second, "Clinic.Orders"); report.Dispose();
        Assert.Equal(0, second.Reads); Assert.Equal(0, second.Disposals);
        Assert.Throws<ObjectDisposedException>(() => report.RegisterObjectGraph(Array.Empty<Parent>(), "Clinic.Orders"));
    }

    /// <summary>已保存图模板在新实例中不能用平面/JSON空身份冒充图；真实重注册后恢复，旧普通序列未枚举。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FreshReportRequiresGraphForSavedGeneratedRelationships(bool objects)
    {
        using Report seed = await Report.FromStringAsync(GraphSeed); seed.RegisterObjectGraph(Array.Empty<Parent>(), "Clinic.Orders");
        using Report fresh = await Report.FromStringAsync(await seed.SaveToStringAsync());
        fresh.RegisterJsonData("Header", "[{\"Name\":\"外部行\",\"__ArtsReportRowId\":null}]"); Probe<Line> lines = new([new() { Price = 1m }]);
        if (objects) fresh.RegisterData((IEnumerable)lines, "Details");
        else fresh.RegisterJsonData("Details", "[{\"Price\":1,\"__ArtsReportParentRowId\":null,\"__ArtsReportRowId\":null}]");
        Assert.Contains("RegisterObjectGraph", (await Assert.ThrowsAsync<ReportDataSourceException>(() => fresh.PrepareAsync())).Message); Assert.Equal(0, lines.Reads);
        ReportDataField? oldCollectionField = fresh.Document.DataSources.Single(source => source.Name == "Details").Fields.SingleOrDefault(field => field.Name == "Tags");
        Probe<Parent> root = new([new() { Name = "真实重建身份", Lines = [new() { Price = 9m }] }]); fresh.RegisterObjectGraph(root, "Clinic.Orders");
        if (oldCollectionField is not null)
        {
            var retired = fresh.Document.DataSources.Single(source => source.Name == "Details").Fields.Single(field => field.Name == "Tags");
            Assert.False(retired.Enabled); Assert.True(oldCollectionField.Enabled); Assert.NotSame(oldCollectionField, retired);
        }
        string csv = Encoding.UTF8.GetString((await fresh.RenderAsync(RenderFormat.Csv)).Content); Assert.Contains("真实重建身份", csv); Assert.Contains("9", csv); Assert.Equal(1, root.Reads); Assert.Equal(0, lines.Reads);
    }

    /// <summary>宿主持有的可释放序列，报表不得获得其所有权。</summary>
    private sealed class DisposableSequence<T>(IEnumerable<T> rows) : IEnumerable<T>, IDisposable
    {
        internal int Reads, Disposals;
        /// <summary>仅在真实执行时记录枚举。</summary>
        public IEnumerator<T> GetEnumerator() { Reads++; return rows.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        /// <summary>由宿主调用才允许记录整体释放。</summary>
        public void Dispose() => Disposals++;
    }
}
