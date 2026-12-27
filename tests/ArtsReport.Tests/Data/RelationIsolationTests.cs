using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Data;

/// <summary>关联失效不能扩展为其他单据明细；缺失字段不同于字段存在且值为null，全部使用内存表。</summary>
public sealed class RelationIsolationTests
{
    /// <summary>关系禁用/失效或显式键不完整时不得误输出全部明细。</summary>
    [Theory]
    [InlineData("disabled-auto")]
    [InlineData("disabled-named")]
    [InlineData("missing-named")]
    [InlineData("wrong-endpoint")]
    [InlineData("empty-columns")]
    [InlineData("parent-key-only")]
    [InlineData("detail-key-only")]
    [InlineData("missing-explicit-fields")]
    [InlineData("missing-dictionary-fields")]
    public async Task InvalidAssociationNeverFallsBackToAllChildren(string mode)
    {
        var report = Model(); var child = report.Pages[0].Bands[1]; var relation = Link(); report.DataRelations.Add(relation);
        ReportExecutionContext context = Context();
        switch (mode)
        {
            case "disabled-auto": relation.Enabled = false; break;
            case "disabled-named": relation.Enabled = false; child.RelationName = "Link"; break;
            case "missing-named": report.DataRelations.Clear(); child.RelationName = "MissingLink"; break;
            case "wrong-endpoint": child.RelationName = "Link"; relation.ParentDataSourceName = "Other"; break;
            case "empty-columns": relation.ParentColumns = ""; break;
            case "parent-key-only": child.ParentKeyExpression = "Missing"; break;
            case "detail-key-only": child.DetailKeyExpression = "Missing"; break;
            case "missing-explicit-fields": child.ParentKeyExpression = "[Fields.Missing]"; child.DetailKeyExpression = "[Fields.Missing]"; break;
            case "missing-dictionary-fields": relation.ParentColumns = "Missing"; relation.ChildColumns = "Missing"; break;
        }
        var layout = await LayoutAsync(report, context);
        Assert.Empty(layout.Pages.SelectMany(page => page.Bands).Where(band => band.SourceName == "Detail"));
        Assert.Equal(new[] { "主单A", "主单B" }, Text(layout));
    }

    /// <summary>一个禁用候选不阻止另一个正确启用关系，但不能选择禁用关系读取其他键。</summary>
    [Fact]
    public async Task EnabledAssociationStillSeparatesTwoDocuments()
    {
        ReportDocument report = Model(); var disabled = Link(); disabled.Enabled = false;
        report.DataRelations.Add(disabled); var enabled = Link(); enabled.Name = "Active"; report.DataRelations.Add(enabled);
        Assert.Equal(new[] { "主单A", "明细A", "主单B", "明细B" }, Text(await LayoutAsync(report, Context())));
    }

    /// <summary>没有任何关系声明的历史独立子表仍允许重复；不能把关系禁用当成同一种情形。</summary>
    [Fact]
    public async Task DeliberatelyUnrelatedChildRetainsExistingRepetition()
    {
        var layout = await LayoutAsync(Model(), Context());
        Assert.Equal(new[] { "主单A", "明细A", "明细B", "主单B", "明细A", "明细B" }, Text(layout));
    }

    /// <summary>显式键仍优先于Dictionary关系，正常字段保持隔离和原字段表达式语义。</summary>
    [Fact]
    public async Task CompleteExplicitKeysStillMatchEachDocument()
    {
        var report = Model(); var child = report.Pages[0].Bands[1]; child.ParentKeyExpression = "[Fields.Id]"; child.DetailKeyExpression = "[Fields.ParentId]";
        var disabled = Link(); disabled.Enabled = false; report.DataRelations.Add(disabled);
        Assert.Equal(new[] { "主单A", "明细A", "主单B", "明细B" }, Text(await LayoutAsync(report, Context())));
    }

    /// <summary>缺失列不得以null键匹配另一个缺失列或显式null列，正反导航共用规则。</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task MissingColumnDoesNotActAsNullKey(bool parentHasKey, bool childHasKey)
    {
        var report = Model(); report.DataRelations.Add(Link());
        var parent = Row("Id", null, "不应泄漏的主单"); var child = Row("ParentId", null, "不应泄漏的明细");
        if (!parentHasKey) parent = new(new Dictionary<string, object?> { ["Label"] = "不应泄漏的主单" });
        if (!childHasKey) child = new(new Dictionary<string, object?> { ["Label"] = "不应泄漏的明细" });
        ReportExecutionContext context = new(); context.SetTable(new("Parents", [parent])); context.SetTable(new("Children", [child]));
        Assert.DoesNotContain("不应泄漏的明细", Text(await LayoutAsync(report, context)));
        report.Pages[0].Bands.RemoveAt(0); report.Pages[0].Bands[0].ParentBandName = null;
        ((TextObject)report.Pages[0].Bands[0].Components[0]).Expression = "[Fields.Link.Label]";
        Assert.Equal(new[] { "" }, Text(await LayoutAsync(report, context)));
    }

    /// <summary>明确存在的null键保留既有匹配约定；不能为修缺列而破坏已有null关系模板。</summary>
    [Fact]
    public async Task PresentNullColumnsKeepTheirExistingSemantics()
    {
        var report = Model(); report.DataRelations.Add(Link()); ReportExecutionContext context = new();
        context.SetTable(new("Parents", [Row("Id", null, "空键主单")])); context.SetTable(new("Children", [Row("ParentId", DBNull.Value, "空键明细")]));
        Assert.Equal(new[] { "空键主单", "空键明细" }, Text(await LayoutAsync(report, context)));
    }

    /// <summary>复合键中任一列缺失都使整行不参与关联，不能抢在有效空键父行之前污染父字段导航。</summary>
    [Fact]
    public async Task MissingCompositePartIsExcludedInBothDirections()
    {
        var report = Model(); var relation = Link(); relation.ParentColumns = "Partition,Id"; relation.ChildColumns = "Partition,ParentId"; report.DataRelations.Add(relation);
        var invalidParent = new ReportDataRow(new Dictionary<string, object?> { ["Partition"] = "P", ["Label"] = "缺列主单" });
        var validParent = Row("Id", null, "有效主单"); validParent.Set("Partition", "P");
        var invalidChild = new ReportDataRow(new Dictionary<string, object?> { ["Partition"] = "P", ["Label"] = "缺列明细" });
        var validChild = Row("ParentId", null, "有效明细"); validChild.Set("Partition", "P");
        ReportExecutionContext context = new(); context.SetTable(new("Parents", [invalidParent, validParent])); context.SetTable(new("Children", [invalidChild, validChild]));
        Assert.Equal(new[] { "缺列主单", "有效主单", "有效明细" }, Text(await LayoutAsync(report, context)));
        report.Pages[0].Bands.RemoveAt(0); report.Pages[0].Bands[0].ParentBandName = null;
        ((TextObject)report.Pages[0].Bands[0].Components[0]).Expression = "[Fields.Link.Label]";
        Assert.Equal(new[] { "", "有效主单" }, Text(await LayoutAsync(report, context)));
    }

    /// <summary>三格式保留禁用关系，真实门面准备/CSV/冻结PNG/PDF不串明细；重新启用后按各自父键匹配。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task DisabledRelationRoundTripsAndPreparedExportsStayIsolated(string format)
    {
        using Report seed = await Report.FromStringAsync("{}"); seed.Document.Pages = Model().Pages;
        seed.Document.DataSources = [new() { Name = "Parents" }, new() { Name = "Children" }];
        var relation = Link(); relation.Enabled = false; seed.Document.DataRelations.Add(relation);
        using Report report = await Report.FromStringAsync(await seed.SaveToStringAsync("isolation." + format), "isolation." + format);
        Assert.False(Assert.Single(report.Document.DataRelations).Enabled);
        int reads = 0; bool allow = true;
        report.RegisterData(Rows(true), "Parents"); report.RegisterData(Rows(false), "Children"); Assert.Equal(0, reads);
        string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content);
        Assert.Contains("主单A", csv); Assert.Contains("主单B", csv); Assert.DoesNotContain("明细A", csv); Assert.DoesNotContain("明细B", csv); Assert.Equal(2, reads);
        allow = false;
        Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Png)).Content);
        Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Pdf)).Content); Assert.Equal(2, reads);
        report.Document.DataRelations[0].Enabled = true; allow = true;
        csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content);
        Assert.Equal(4, reads); Assert.Equal(1, csv.Split("明细A").Length - 1); Assert.Equal(1, csv.Split("明细B").Length - 1);

        IEnumerable<Dictionary<string, object?>> Rows(bool parent)
        {
            reads++; if (!allow) throw new InvalidOperationException("冻结输出不得重读数据。");
            yield return new() { [parent ? "Id" : "ParentId"] = 1, ["Label"] = parent ? "主单A" : "明细A" };
            yield return new() { [parent ? "Id" : "ParentId"] = 2, ["Label"] = parent ? "主单B" : "明细B" };
        }
    }

    /// <summary>定义普通主带及可选关联的子带，不涉及设备和外部数据。</summary>
    private static ReportDocument Model() => new()
    {
        Pages = [new() { Bands = [
            new() { Name = "Master", Kind = ReportBandKind.Data, DataSourceName = "Parents", Height = 8, Components = [new TextObject { Width = 70, Height = 6, Expression = "[Fields.Label]" }] },
            new() { Name = "Detail", Kind = ReportBandKind.Data, DataSourceName = "Children", ParentBandName = "Master", Height = 8, Components = [new TextObject { Width = 70, Height = 6, Expression = "[Fields.Label]" }] },
        ] }],
    };

    /// <summary>两个主单和各自明细用于检测串单。</summary>
    private static ReportExecutionContext Context()
    {
        ReportExecutionContext context = new(); context.SetTable(new("Parents", [Row("Id", 1, "主单A"), Row("Id", 2, "主单B")]));
        context.SetTable(new("Children", [Row("ParentId", 1, "明细A"), Row("ParentId", 2, "明细B")])); return context;
    }

    /// <summary>创建含业务标签的单列关系行。</summary>
    private static ReportDataRow Row(string key, object? value, string label) => new(new Dictionary<string, object?> { [key] = value, ["Label"] = label });

    /// <summary>创建父子关系声明。</summary>
    private static ReportDataRelation Link() => new() { Name = "Link", ParentDataSourceName = "Parents", ChildDataSourceName = "Children", ParentColumns = "Id", ChildColumns = "ParentId" };

    /// <summary>使用正式布局和表达式链路，不用替身关系算法。</summary>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, ReportExecutionContext context)
    {
        BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context, EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }

    /// <summary>读取实际布局输出文字。</summary>
    private static string[] Text(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();
}
