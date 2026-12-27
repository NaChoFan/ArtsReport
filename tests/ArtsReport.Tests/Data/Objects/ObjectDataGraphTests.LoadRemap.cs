using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>三格式同域改名只重映射元数据，加载零读取，旧准备冻结保留，追加使用同一宿主的新值。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task TemplateLoadRemapsGraphNamesWithoutReadingRows(string format)
    {
        Line line = new() { Price = 1m }; Probe<Line> lines = new([line], singleUse: false); Parent parent = new() { Name = "切换前", Lines = lines };
        Probe<Parent> rows = new([parent], singleUse: false); using Report report = await Report.FromStringAsync(GraphSeed); report.RegisterObjectGraph(rows, "Clinic.Orders"); await report.PrepareAsync();
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync());
        RenameGraphTemplate(editor.Document, new Dictionary<string, string> { ["Header"] = "新主表", ["Details"] = "新明细", ["Tags"] = "新末级", ["Unused"] = "新备用" });
        var relation = editor.Document.DataRelations.Single(edge => edge.ChildDataSourceName == "新明细"); string oldRelation = relation.Name; relation.Name = "新主从关系";
        var child = editor.Document.Pages[0].Bands[1]; Assert.Equal(oldRelation, child.RelationName); child.RelationName = relation.Name;
        child.Components.Add(new TextObject { Name = "ParentName", Left = 50, Width = 65, Height = 6, Expression = "[Fields.新主表.Name]" });
        parent.Name = "切换后"; line.Price = 2m;
        await report.LoadFromStringAsync(await editor.SaveToStringAsync("changed." + format), "changed." + format);
        Assert.Equal(1, rows.Reads); Assert.Equal(1, lines.Reads); Assert.Equal("新主表", report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders").Name);
        Assert.Contains("切换前", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
        await report.PrepareAsync(append: true);
        string csv = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content); Assert.Contains("切换前", csv); Assert.Contains("切换后", csv); Assert.Contains("2", csv);
        Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Png)).Content); Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Pdf)).Content);
        Assert.Equal(2, rows.Reads); Assert.Equal(2, lines.Reads); Assert.Equal("must-not-run", report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders").Query);
    }

    /// <summary>旧图名称可整体交换，不能按旧字典逐项提交导致旧父/子数据串到同名新源。</summary>
    [Fact]
    public async Task TemplateLoadCanSwapOwnedGraphNames()
    {
        Probe<Parent> rows = new([new() { Name = "交换主单", Lines = [new() { Price = 3m }] }]); using Report report = await Report.FromStringAsync(GraphSeed); report.RegisterObjectGraph(rows, "Clinic.Orders");
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync()); RenameGraphTemplate(editor.Document, new Dictionary<string, string> { ["Header"] = "Details", ["Details"] = "Header" });
        await report.LoadFromStringAsync(await editor.SaveToStringAsync()); Assert.Equal(0, rows.Reads);
        Assert.Equal("Details", report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders").Name); Assert.Equal("Header", report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders.Lines").Name);
        string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content); Assert.Contains("交换主单", csv); Assert.Contains("3", csv); Assert.Equal(1, rows.Reads);
    }

    /// <summary>普通运行绑定没有模型节点时也不能被新图名覆盖，失败保持旧对象/字段/准备与绑定。</summary>
    [Fact]
    public async Task TemplateLoadDoesNotStealAnOrdinaryRuntimeSlot()
    {
        Probe<Parent> rows = new([new() { Name = "原有效图" }], singleUse: false); using Report report = await Report.FromStringAsync(GraphSeed); report.RegisterObjectGraph(rows, "Clinic.Orders"); await report.PrepareAsync();
        report.RegisterData("Taken", new[] { 1 }, _ => throw new InvalidOperationException("普通备用绑定不能枚举"));
        ReportDocument old = report.Document; var fields = old.DataSources[0].Fields;
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync()); RenameGraphTemplate(editor.Document, new Dictionary<string, string> { ["Header"] = "Taken" });
        string changed = await editor.SaveToStringAsync(); await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadFromStringAsync(changed));
        Assert.Same(old, report.Document); Assert.Same(fields, report.Document.DataSources[0].Fields); Assert.True(report.IsPrepared);
        Assert.Contains("原有效图", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content)); Assert.Equal(1, rows.Reads);
        await report.PrepareAsync(); Assert.Equal(2, rows.Reads);
    }

    /// <summary>只修改新模板明确的内部引用，测试不依靠加载器猜测或重写表达式。</summary>
    private static void RenameGraphTemplate(ReportDocument document, IReadOnlyDictionary<string, string> names)
    {
        foreach (var source in document.DataSources) if (names.TryGetValue(source.Name, out string? name)) source.Name = name;
        foreach (var edge in document.DataRelations)
        {
            if (names.TryGetValue(edge.ParentDataSourceName, out string? parent)) edge.ParentDataSourceName = parent;
            if (names.TryGetValue(edge.ChildDataSourceName, out string? child)) edge.ChildDataSourceName = child;
        }
        foreach (var band in document.Pages.SelectMany(page => page.Bands))
            if (band.DataSourceName is { } source && names.TryGetValue(source, out string? name)) band.DataSourceName = name;
    }
}
