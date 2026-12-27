using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>新文档末尾的图失败也不能部分提交前一个图的改名，旧字段/绑定/冻结快照保持。</summary>
    [Fact]
    public async Task MultiGraphLoadFailureDoesNotPartiallyRemapFirstGraph()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([new() { Name = "旧多图" }], singleUse: false);
        report.RegisterObjectGraph(root, "Clinic.Orders"); report.RegisterObjectGraph(Array.Empty<Parent>(), "OtherOrders", 2); await report.PrepareAsync();
        ReportDocument previous = report.Document; var fields = previous.DataSources[0].Fields;
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync()); RenameGraphTemplate(editor.Document, new Dictionary<string, string> { ["Header"] = "NewHeader" });
        editor.Document.DataSources.Add(new() { Name = "DuplicateLast", ReferenceName = "OtherOrders.Lines" });
        string invalid = await editor.SaveToStringAsync(); await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadFromStringAsync(invalid));
        Assert.Same(previous, report.Document); Assert.Same(fields, report.Document.DataSources[0].Fields); Assert.True(report.IsPrepared);
        Assert.Contains("旧多图", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content)); Assert.Equal(1, root.Reads);
        await report.PrepareAsync(); Assert.Equal(2, root.Reads);
    }

    /// <summary>退休绑定按引用迁移到新名，不能复用旧图根；普通根仍按普通API名称绑定，不作猜测。</summary>
    [Fact]
    public async Task RetiredProtectionMovesToRenamedDescendant()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([new()]); report.RegisterObjectGraph(root, "Clinic.Orders");
        report.RegisterJsonData("Header", "[{\"Name\":\"普通新根\"}]");
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync()); RenameGraphTemplate(editor.Document, new Dictionary<string, string> { ["Details"] = "D2", ["Tags"] = "T2", ["Unused"] = "U2" });
        await report.LoadFromStringAsync(await editor.SaveToStringAsync());
        Assert.Contains("退役", (await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync())).Message); Assert.Equal(0, root.Reads);
        report.RegisterJsonData("D2", "[]"); foreach (var edge in report.Document.DataRelations) edge.Enabled = false;
        Assert.Contains("普通新根", Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content)); Assert.Equal(0, root.Reads);
    }

    /// <summary>缺少以前禁用的节点只补无查询/禁用定义，不能访问宿主来猜测结构。</summary>
    [Fact]
    public async Task MissingDormantGraphNodeIsRecreatedWithoutQueryOrRead()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([]); report.RegisterObjectGraph(root, "Clinic.Orders");
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync());
        var dormant = editor.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders.Unused");
        editor.Document.DataSources.Remove(dormant); editor.Document.DataRelations.RemoveAll(edge => edge.ChildDataSourceName == dormant.Name);
        await report.LoadFromStringAsync(await editor.SaveToStringAsync());
        var restored = report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders.Unused");
        Assert.False(restored.Enabled); Assert.Equal(ReportDataSourceKind.Object, restored.Kind); Assert.Null(restored.Query); Assert.Empty(restored.Source); Assert.Equal(0, root.Reads);
    }

    /// <summary>未知路径、启用节点丢失、重复名称或关系改到其他源均在替换旧文档前失败。</summary>
    [Theory]
    [InlineData("unknown")]
    [InlineData("missing-active")]
    [InlineData("duplicate-name")]
    [InlineData("wrong-endpoint")]
    [InlineData("wrong-columns")]
    public async Task InvalidLoadGraphMetadataKeepsCurrentDocument(string mode)
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> root = new([new() { Name = "保持旧值" }], singleUse: false); report.RegisterObjectGraph(root, "Clinic.Orders"); await report.PrepareAsync();
        ReportDocument previous = report.Document; using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync());
        switch (mode)
        {
            case "unknown": editor.Document.DataSources.Add(new() { Name = "Unknown", ReferenceName = "Clinic.Orders.NewPath", Kind = ReportDataSourceKind.Sql, Query = "must-not-run" }); break;
            case "missing-active": editor.Document.DataSources.RemoveAll(source => source.ReferenceName == "Clinic.Orders.Lines"); break;
            case "duplicate-name": editor.Document.DataSources.Add(new() { Name = "Header", ReferenceName = "Other.Source" }); break;
            case "wrong-endpoint": editor.Document.DataRelations.Single(edge => edge.ChildDataSourceName == "Details").ParentDataSourceName = "Other.Source"; break;
            case "wrong-columns": editor.Document.DataRelations.Single(edge => edge.ChildDataSourceName == "Details").ParentColumns = "Name"; break;
        }
        string invalid = await editor.SaveToStringAsync(); await Assert.ThrowsAnyAsync<Exception>(() => report.LoadFromStringAsync(invalid));
        Assert.Same(previous, report.Document); Assert.True(report.IsPrepared); Assert.Equal(1, root.Reads);
        Assert.Contains("保持旧值", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
        await report.PrepareAsync(); Assert.Equal(2, root.Reads);
    }

    /// <summary>已普通覆盖的子源不隐式搬移；显式准备新名普通绑定后可切换，旧图分支不复活。</summary>
    [Fact]
    public async Task PartiallyReplacedGraphRequiresExplicitOrdinaryNewNameBinding()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Parent parent = new() { Name = "父保留", Lines = [new() { Price = 1m }] }; Probe<Parent> root = new([parent]); report.RegisterObjectGraph(root, "Clinic.Orders");
        report.RegisterJsonData("Details", "[]"); report.Document.DataRelations.Single(edge => edge.ChildDataSourceName == "Details").Enabled = false;
        using Report editor = await Report.FromStringAsync(await report.SaveToStringAsync()); RenameGraphTemplate(editor.Document, new Dictionary<string, string> { ["Header"] = "H2", ["Details"] = "D2", ["Tags"] = "T2", ["Unused"] = "U2" });
        string next = await editor.SaveToStringAsync(); ReportDocument previous = report.Document;
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadFromStringAsync(next)); Assert.Same(previous, report.Document); Assert.Equal(0, root.Reads);
        report.RegisterJsonData("D2", "[]"); await report.LoadFromStringAsync(next);
        Assert.Contains("父保留", Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content)); Assert.Equal(1, root.Reads); Assert.Equal(0, parent.LineReads);
    }
}
