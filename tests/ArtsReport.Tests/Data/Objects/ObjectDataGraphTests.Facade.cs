using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    private const string GraphSeed = """
    {"dataSources":[
      {"name":"Header","referenceName":"Clinic.Orders","kind":"Sql","query":"must-not-run","enabled":true,"fields":[{"name":"Name","displayName":"原有标题"}]},
      {"name":"Details","referenceName":"Clinic.Orders.Lines","enabled":true},
      {"name":"Tags","referenceName":"Clinic.Orders.Lines.Tags","enabled":false}],
     "pages":[{"bands":[
      {"name":"Master","kind":"Data","dataSourceName":"Header","height":8,"components":[{"$type":"text","name":"Title","expression":"[Fields.Name]","width":65,"height":6}]},
      {"name":"Detail","kind":"Data","dataSourceName":"Details","parentBandName":"Master","height":8,"components":[{"$type":"text","name":"Price","expression":"[Fields.Price]","width":45,"height":6}]}]}]}
    """;

    /// <summary>公开入口不枚举，保留已有模板对象/字段/名称/查询，正式准备和冻结导出只取一次。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task FacadeGraphRegistrationReachesPreparedExports(string format)
    {
        using Report seed = await Report.FromStringAsync(GraphSeed); using Report report = await Report.FromStringAsync(await seed.SaveToStringAsync("seed." + format), "seed." + format);
        var header = report.Document.DataSources.Single(source => source.Name == "Header"); var field = header.Fields.Single();
        Probe<Line> lines = new([new() { Price = 12.5m }]); Probe<Parent> rows = new([new() { Name = "门面主单", Lines = lines }]);
        report.RegisterObjectGraph(rows, "Clinic.Orders", maximumDepth: 1);
        Assert.Equal(0, rows.Reads); Assert.Equal(0, lines.Reads); Assert.Same(header, report.Document.DataSources.Single(source => source.Name == "Header")); Assert.Same(field, header.Fields.Single(item => item.Name == "Name"));
        Assert.Equal("原有标题", field.DisplayName); Assert.True(header.Enabled); Assert.Equal("must-not-run", header.Query); Assert.Equal(ReportDataSourceKind.Sql, header.Kind);
        Assert.False(report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Orders.Unused").Enabled);
        Assert.False(string.IsNullOrEmpty(report.Document.Pages[0].Bands[1].RelationName));
        string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content); Assert.Contains("门面主单", csv); Assert.Contains("12.5", csv);
        Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Png)).Content); Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Pdf)).Content);
        Assert.Equal(1, rows.Reads); Assert.Equal(1, lines.Reads);
    }

    /// <summary>新源默认禁用，同域重注册不重复字典；准备追加使用新数据，原准备结果不重求值。</summary>
    [Fact]
    public async Task FacadeReRegistrationAndAppendReadNewData()
    {
        using Report report = await Report.FromStringAsync(GraphSeed);
        Probe<Parent> first = new([new() { Name = "首批", Lines = [new() { Price = 1m }] }]); report.RegisterObjectGraph(first, "Clinic.Orders");
        await report.PrepareAsync(); int sources = report.Document.DataSources.Count, relations = report.Document.DataRelations.Count;
        Probe<Parent> second = new([new() { Name = "次批", Lines = [new() { Price = 2m }] }]); report.RegisterObjectGraph(second, "clinic.orders", 1);
        Assert.Equal(sources, report.Document.DataSources.Count); Assert.Equal(relations, report.Document.DataRelations.Count);
        await report.PrepareAsync(append: true); string csv = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        Assert.Contains("首批", csv); Assert.Contains("次批", csv); Assert.Equal(1, first.Reads); Assert.Equal(1, second.Reads);
    }

    /// <summary>已有末级引用有歧义时注册失败，旧绑定及准备快照保留。</summary>
    [Fact]
    public async Task FailedFacadeGraphRegistrationPreservesOldBindingAndPreparedResult()
    {
        using Report report = await Report.FromStringAsync(GraphSeed); Probe<Parent> old = new([new() { Name = "旧有效主单" }], singleUse: false); report.RegisterObjectGraph(old, "Clinic.Orders"); await report.PrepareAsync();
        ReportDataSource duplicate = new() { Name = "Duplicate", ReferenceName = "Clinic.Orders.Lines.Tags" }; report.Document.DataSources.Add(duplicate);
        Probe<Parent> next = new([new() { Name = "不得读取" }]); Assert.Throws<ArgumentException>(() => report.RegisterObjectGraph(next, "Clinic.Orders"));
        Assert.True(report.IsPrepared); Assert.Equal(0, next.Reads); Assert.Contains("旧有效主单", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
        report.Document.DataSources.Remove(duplicate); await report.PrepareAsync(); Assert.Equal(2, old.Reads); Assert.Equal(0, next.Reads);
    }

    /// <summary>旧自然键或跨级父带不能误带入图，注册必须先失败，不能留下半组字典。</summary>
    [Theory]
    [InlineData("relation")]
    [InlineData("explicit-key")]
    [InlineData("wrong-parent")]
    public async Task FacadeRejectsUnsafeBandAssociationsBeforeCommit(string mode)
    {
        using Report report = await Report.FromStringAsync(GraphSeed); var band = report.Document.Pages[0].Bands[1];
        if (mode == "relation") band.RelationName = "LegacyNaturalKey";
        if (mode == "explicit-key") { band.ParentKeyExpression = "Id"; band.DetailKeyExpression = "ParentId"; }
        if (mode == "wrong-parent") band.ParentBandName = "MissingMaster";
        int count = report.Document.DataSources.Count; Probe<Parent> rows = new([]);
        Assert.Throws<ArgumentException>(() => report.RegisterObjectGraph(rows, "Clinic.Orders")); Assert.Equal(count, report.Document.DataSources.Count); Assert.Empty(report.Document.DataRelations); Assert.Equal(0, rows.Reads);
        Assert.DoesNotContain(report.Document.DataSources.SelectMany(source => source.Fields), field => field.Name == ObjectDataGraph.RowIdentityField);
    }
}
