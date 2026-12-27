using System.Collections;
using System.Text;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

public sealed partial class ObjectDataGraphTests
{
    /// <summary>三参数正式入口读取两张无自然键单据，不串明细；三种模板保存/重开后低初始层级仍保留深层需求。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task RegisterDataWithLevelPreservesTemplateAndIsolatesDetails(string format)
    {
        using Report seed = await Report.FromStringAsync(GraphSeed);
        using Report report = await Report.FromStringAsync(await seed.SaveToStringAsync("seed." + format), "seed." + format);
        Probe<Line> first = new([new() { Price = 11m }]), second = new([new() { Price = 22m }]);
        Parent firstParent = new() { Name = "挂号甲", Lines = first }, secondParent = new() { Name = "挂号乙", Lines = second };
        Probe<Parent> root = new([firstParent, secondParent]);
        var header = report.Document.DataSources[0]; var field = header.Fields[0];
        report.RegisterData(root, "Clinic.Orders", maxNestingLevel: 1);
        Assert.Equal(0, root.Reads); Assert.Equal(0, firstParent.LineReads);
        Assert.Same(header, report.Document.DataSources[0]); Assert.Same(field, header.Fields[0]);
        Assert.Equal("must-not-run", header.Query); Assert.True(header.Enabled);
        var layout = await report.PrepareAsync();
        Assert.Equal(new[] { "挂号甲", "11", "挂号乙", "22" }, layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        Assert.Equal(1, root.Reads); Assert.Equal(1, first.Reads); Assert.Equal(1, second.Reads);
        Assert.Equal(0, firstParent.UnusedReads); Assert.Equal(0, secondParent.UnusedReads);
    }

    /// <summary>空集合无需首行，初始深度只决定新模板的集合树；新源全部禁用，不隐式执行。</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task RegisterDataWithLevelDiscoversEmptyTypeWithoutReading(int level, bool tags)
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[]}");
        Probe<Parent> rows = new([]); report.RegisterData(rows, "Orders", level);
        Assert.Equal(0, rows.Reads); Assert.All(report.Document.DataSources, source => Assert.False(source.Enabled));
        Assert.Equal(level > 1, report.Document.DataSources.Any(source => source.ReferenceName == "Orders.Lines"));
        Assert.Equal(tags, report.Document.DataSources.Any(source => source.ReferenceName == "Orders.Lines.Tags"));
    }

    /// <summary>坏层级在提交前拒绝，旧绑定与已准备输出不变；异常参数名对应新增公共签名。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(17)]
    public async Task RegisterDataWithInvalidLevelPreservesOldBatch(int level)
    {
        using Report report = await Report.FromStringAsync(GraphSeed);
        Probe<Parent> old = new([new() { Name = "有效批次" }]); report.RegisterData(old, "Clinic.Orders", 3); await report.PrepareAsync();
        var prepared = report.PreparedPages; string template = await report.SaveToStringAsync(); Probe<Parent> next = new([]);
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => report.RegisterData(next, "Clinic.Orders", level));
        Assert.Equal("maxNestingLevel", error.ParamName); Assert.Same(prepared, report.PreparedPages);
        Assert.Equal(template, await report.SaveToStringAsync()); Assert.Equal(0, next.Reads);
        Assert.Contains("有效批次", Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Csv)).Content));
    }

    /// <summary>三参数图与旧两参数平面覆盖共用退役保护，不允许静默复用旧明细。</summary>
    [Fact]
    public async Task RegisterDataOverloadsShareGraphRetirement()
    {
        using Report report = await Report.FromStringAsync(GraphSeed);
        Probe<Parent> old = new([new()]); report.RegisterData(old, "Clinic.Orders", 3);
        report.RegisterData((IEnumerable)new[] { new { Name = "新平面行" } }, "Header");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync()); Assert.Equal(0, old.Reads);
        Probe<Parent> fresh = new([new() { Name = "新对象图" }]); report.RegisterData(fresh, "Clinic.Orders", 1);
        await report.PrepareAsync(); Assert.Equal(1, fresh.Reads); Assert.Equal(0, old.Reads);
    }

    /// <summary>未知字典行显式拒绝，不反射容器或取首条猜测；旧平面入口和字典投影继续可用。</summary>
    [Fact]
    public async Task RegisterDataWithLevelRejectsUnknownDictionaryRowsBeforeCommit()
    {
        using Report report = await Report.FromStringAsync(GraphSeed);
        string template = await report.SaveToStringAsync();
        Assert.Throws<ReportDataSourceException>(() => report.RegisterData(new[] { new Dictionary<string, object?> { ["Name"] = "不猜测" } }, "Clinic.Orders", 2));
        Assert.Equal(template, await report.SaveToStringAsync());
    }
}
