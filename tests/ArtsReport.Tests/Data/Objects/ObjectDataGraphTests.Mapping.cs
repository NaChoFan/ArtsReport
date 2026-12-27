using ArtsReport.Data;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>按ReferenceName整组映射，不读业务数据，不改原计划，关系端点随映射而稳定关系引用不变。</summary>
    [Fact]
    public void NameMappingIsDeferredAndPreservesOriginalPlan()
    {
        Probe<Parent> rows = new([]); var original = ObjectDataGraph.Create(rows, "Clinic.Orders");
        var mapped = original.WithDataSourceNames(new Dictionary<string, string> { ["clinic.orders"] = "已有主表", ["Clinic.Orders.Lines"] = "已有明细" });
        Assert.Equal(0, rows.Reads); Assert.NotEqual(original.GetDataSourceName("Clinic.Orders"), mapped.GetDataSourceName("Clinic.Orders"));
        Assert.Equal("已有主表", mapped.GetDataSourceName("Clinic.Orders")); Assert.Equal("已有明细", mapped.GetDataSourceName("Clinic.Orders.Lines"));
        Assert.Equal(original.GetDataSourceName("Clinic.Orders.Lines.Tags"), mapped.GetDataSourceName("Clinic.Orders.Lines.Tags"));
        var before = original.CreateRelations().Single(edge => edge.ChildDataSourceName == original.GetDataSourceName("Clinic.Orders.Lines"));
        var after = mapped.CreateRelations().Single(edge => edge.ChildDataSourceName == "已有明细");
        Assert.Equal(before.Name, after.Name); Assert.Equal(before.ReferenceName, after.ReferenceName);
        Assert.Equal("已有主表", after.ParentDataSourceName); Assert.Equal(before.ParentColumns, after.ParentColumns); Assert.Equal(before.ChildColumns, after.ChildColumns);
        Assert.Equal("Clinic.Orders", mapped.CreateDataSources().Single(source => source.Name == "已有主表").ReferenceName);
        Assert.All(mapped.CreateDataSources(), source => Assert.False(source.Enabled));
    }

    /// <summary>非法内部名必须拒绝，不把会导致FRX空明细的点分路径或显示标题偷偷当作Name。</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Header.Detail")]
    [InlineData("[Header]")]
    [InlineData("Header Detail")]
    [InlineData("Header-Detail")]
    [InlineData("1Header")]
    [InlineData("A\u200BB")]
    [InlineData("A\u0000B")]
    public void InvalidMappedNamesDoNotChangeThePlan(string name)
    {
        var original = ObjectDataGraph.Create(Array.Empty<Parent>(), "Orders");
        Assert.Throws<ArgumentException>(() => original.WithDataSourceNames(new Dictionary<string, string> { ["Orders"] = name }));
        Assert.Equal("Orders", original.GetDataSourceName("Orders"));
    }

    /// <summary>中文、组合字母和补充平面Unicode字母不被ASCII限制误拒绝。</summary>
    [Theory]
    [InlineData("已有主表")]
    [InlineData("e\u0301")]
    [InlineData("_\U00010400")]
    public void UnicodeIdentifiersCanBeMapped(string name)
    {
        var original = ObjectDataGraph.Create(Array.Empty<Parent>(), "Orders");
        Assert.Equal(name, original.WithDataSourceNames(new Dictionary<string, string> { ["Orders"] = name }).GetDataSourceName("Orders"));
    }

    /// <summary>未知路径/大小写重复路径/大小写重名/与未映射节点冲突均整组失败。</summary>
    [Theory]
    [InlineData("unknown")]
    [InlineData("duplicate-reference")]
    [InlineData("duplicate-name")]
    [InlineData("unmapped-collision")]
    [InlineData("internal-key")]
    public void MappingConflictsAreRejectedAtomically(string mode)
    {
        Probe<Parent> rows = new([]); var original = ObjectDataGraph.Create(rows, "Orders");
        string childName = original.GetDataSourceName("Orders.Lines");
        Dictionary<string, string> names = mode switch
        {
            "unknown" => new() { ["Orders"] = "Header", ["Orders.Unknown"] = "Other" },
            "duplicate-reference" => new() { ["Orders"] = "Header", ["orders"] = "Header2" },
            "duplicate-name" => new() { ["Orders"] = "Header", ["Orders.Lines"] = "header" },
            "unmapped-collision" => new() { ["Orders"] = childName },
            _ => new() { [childName] = "Detail" },
        };
        Assert.Throws<ArgumentException>(() => original.WithDataSourceNames(names));
        Assert.Equal(0, rows.Reads); Assert.Equal("Orders", original.GetDataSourceName("Orders")); Assert.Equal(childName, original.GetDataSourceName("Orders.Lines"));
    }

    /// <summary>整组交换名称合法，不因逐个映射的临时碰撞误拒绝；两份计划不共享业务行结果。</summary>
    [Fact]
    public async Task NamesCanBeSwappedAndMappedPlanReadsFreshData()
    {
        Line line = new() { Price = 1m }; Probe<Parent> rows = new([new() { Lines = new[] { line } }], singleUse: false);
        var original = ObjectDataGraph.Create(rows, "Orders"); string childName = original.GetDataSourceName("Orders.Lines");
        var mapped = original.WithDataSourceNames(new Dictionary<string, string> { ["Orders"] = childName, ["Orders.Lines"] = "Orders" });
        var (firstModel, firstOptions) = Bind(original, "Orders", "Orders.Lines"); var first = await new ReportDataService().ResolveAsync(firstModel, firstOptions);
        line.Price = 2m; var (secondModel, secondOptions) = Bind(mapped, "Orders", "Orders.Lines"); var second = await new ReportDataService().ResolveAsync(secondModel, secondOptions);
        Assert.Equal(1m, Table(original, first, "Orders.Lines").Rows[0].Get("Price")); Assert.Equal(2m, Table(mapped, second, "Orders.Lines").Rows[0].Get("Price"));
        Assert.Equal(2, rows.Reads); Assert.Equal("Orders", mapped.GetDataSourceName("Orders.Lines")); Assert.Equal(childName, mapped.GetDataSourceName("Orders"));
        Assert.Equal(Table(mapped, second, "Orders").Rows[0].Get(ObjectDataGraph.RowIdentityField), Table(mapped, second, "Orders.Lines").Rows[0].Get(ObjectDataGraph.ParentIdentityField));
    }

    /// <summary>重复映射以当前计划为基底，保留未指定的已有名称和全部稳定注册路径。</summary>
    [Fact]
    public void MappingCanBeComposedWithoutResettingOtherNodes()
    {
        var first = ObjectDataGraph.Create(Array.Empty<Parent>(), "Orders").WithDataSourceNames(new Dictionary<string, string> { ["Orders"] = "Header", ["Orders.Lines"] = "Details" });
        var second = first.WithDataSourceNames(new Dictionary<string, string> { ["Orders.Lines.Tags"] = "Tags" });
        Assert.Equal("Header", second.GetDataSourceName("Orders")); Assert.Equal("Details", second.GetDataSourceName("Orders.Lines")); Assert.Equal("Tags", second.GetDataSourceName("Orders.Lines.Tags"));
        Assert.NotEqual("Tags", first.GetDataSourceName("Orders.Lines.Tags"));
    }
}
