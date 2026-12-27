using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Layout;

/// <summary>组头尾与重复组头的关联字段使用实际根数据带记录源，不按组带自身源名串表。</summary>
public sealed class GroupBandRelationContextTests
{
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"ParentId":1,"G":"group"},{"ParentId":2,"G":"group"}],"Other":[{"ParentId":999,"G":"x"}],"Parents":[{"Id":1,"Name":"RIGHT_A"},{"Id":2,"Name":"RIGHT_B"}],"WrongParents":[{"Id":1,"Name":"DECOY_A"},{"Id":2,"Name":"DECOY_B"}]}}""";

    private static DesignerState Create(string? groupSource, bool repeat)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        foreach (string name in new[] { "Rows", "Other", "Parents", "WrongParents" })
            state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Rows", ParentDataSourceName = "Parents", ChildColumns = "ParentId", ParentColumns = "Id" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Other", ParentDataSourceName = "WrongParents", ChildColumns = "ParentId", ParentColumns = "Id" });
        page.Settings.Height = 45; page.Settings.TopMargin = 5; page.Settings.BottomMargin = 5;
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 20,
            Components = [new TextObject { Name = "Detail", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        page.Bands.Add(new() { Name = "Group1", Kind = ReportBandKind.GroupHeader, DataSourceName = groupSource, Height = 5,
            GroupExpression = "[Fields.G]", RepeatOnEveryPage = repeat,
            Components = [new TextObject { Name = "First", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        page.Bands.Add(new() { Name = "End1", Kind = ReportBandKind.GroupFooter, GroupHeaderName = "Group1", DataSourceName = groupSource, Height = 5,
            Components = [new TextObject { Name = "Last", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        return state;
    }

    private static string[] Values(ReportLayoutDocument layout, string name) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
        .Where(component => component.SourceName == name).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();

    /// <summary>明细及其子带跨页重复根组头时，组头保留根记录关系源，正文仍使用各自明细记录。</summary>
    [Theory]
    [InlineData(false, true, 1)][InlineData(true, true, 1)]
    [InlineData(false, true, 2)][InlineData(true, true, 2)]
    [InlineData(false, false, 1)][InlineData(true, false, 1)]
    public async Task DetailPageRepeatsRootHeaderWithoutBorrowingDetailRelation(bool child, bool repeat, int roots)
    {
        var state = Create("Other", repeat); var page = state.Report.Pages[0];
        page.Bands.RemoveAll(band => band.Kind == ReportBandKind.GroupFooter);
        page.Bands[0].Height = 5;
        state.Report.DataSources.Add(new() { Name = "Details", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Details", ParentDataSourceName = "WrongParents", ChildColumns = "ParentId", ParentColumns = "Id" });
        page.Bands.Add(new() { Name = "Details1", Kind = ReportBandKind.Data, ParentBandName = "Data1", DataSourceName = "Details", Height = child ? 0 : 20,
            Components = child ? [] : [new TextObject { Name = "Nested", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        if (child) page.Bands.Add(new() { Name = "Child1", Kind = ReportBandKind.Child, ParentBandName = "Details1", Height = 20,
            Components = [new TextObject { Name = "Nested", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        var payload = System.Text.Json.Nodes.JsonNode.Parse("""{"version":1,"dataSources":{"Rows":[{"ParentId":1,"G":"group"}],"Other":[],"Parents":[{"Id":1,"Name":"RIGHT_A"},{"Id":2,"Name":"RIGHT_B"}],"WrongParents":[{"Id":2,"Name":"DECOY_DETAIL"}],"Details":[{"ParentId":2},{"ParentId":2},{"ParentId":2}]}}""")!;
        if (roots == 2) payload["dataSources"]!["Rows"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse("""{"ParentId":2,"G":"group"}"""));
        string before = await state.CaptureSavePointAsync();
        var context = await ReportPreviewData.Parse(state.Report, payload.ToJsonString()).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(3 * roots, layout.Pages.Count);
        if (repeat) Assert.All(layout.Pages, physical => Assert.Single(physical.Bands.Where(band => band.SourceName == "Group1")));
        string[] expectedHeaders = repeat
            ? Enumerable.Repeat("RIGHT_A", 3).Concat(roots == 2 ? Enumerable.Repeat("RIGHT_B", 3) : []).ToArray()
            : ["RIGHT_A"];
        Assert.Equal(expectedHeaders, Values(layout, "First"));
        Assert.Equal(Enumerable.Repeat("DECOY_DETAIL", 3 * roots), Values(layout, "Nested"));
        Assert.Null(context.CurrentRow); Assert.Null(context.CurrentDataSourceName);
        Assert.True(await state.ApplyPreviewDataAsync(payload.ToJsonString()));
        string html = await state.PreviewHtmlAsync(); Assert.Contains("RIGHT_A", html); Assert.Contains("DECOY_DETAIL", html);
        if (roots == 2) Assert.Contains("RIGHT_B", html);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        if (repeat)
        {
            state.ValidateReport();
            Assert.Contains(state.ValidationIssues, issue => issue.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED" && issue.Message.Contains("所属根记录"));
        }
    }

    /// <summary>空源或另一源的组头尾都按真实Rows导航，跨页重复组头跟随本页计划行且不串DECOY父表。</summary>
    [Theory]
    [InlineData(null, false)][InlineData("Other", false)][InlineData("Other", true)]
    public async Task GroupRelationsFollowActualDataRoot(string? groupSource, bool repeat)
    {
        var state = Create(groupSource, repeat); var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal(repeat ? new[] { "RIGHT_A", "RIGHT_B" } : new[] { "RIGHT_A" }, Values(layout, "First"));
        Assert.Equal(new[] { "RIGHT_B" }, Values(layout, "Last")); Assert.Equal(new[] { "RIGHT_A", "RIGHT_B" }, Values(layout, "Detail"));
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.Contains("RIGHT_A", html); Assert.Contains("RIGHT_B", html); Assert.DoesNotContain("DECOY", html);
        Assert.Equal(groupSource, state.Report.Pages[0].Bands[1].DataSourceName); Assert.Null(context.CurrentDataSourceName); Assert.Null(context.CurrentRow);
    }

    /// <summary>共享同一组带的多个根源逐计划保留归属，后根不能覆盖前根已生成的计划。</summary>
    [Fact]
    public async Task SharedGroupBandsKeepEachRootOwnership()
    {
        var state = Create("Other", false);
        state.Report.DataSources.Add(new() { Name = "Second", Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ChildDataSourceName = "Second", ParentDataSourceName = "Parents", ChildColumns = "ParentId", ParentColumns = "Id" });
        state.Report.Pages[0].Bands.Add(new() { Name = "Data2", Kind = ReportBandKind.Data, DataSourceName = "Second", Height = 20 });
        var payload = System.Text.Json.Nodes.JsonNode.Parse(Payload)!;
        payload["dataSources"]!["Second"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"ParentId":2,"G":"second"}]""");
        var context = await ReportPreviewData.Parse(state.Report, payload.ToJsonString()).ResolveAsync(state.Report); BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(new[] { "RIGHT_A", "RIGHT_B" }, Values(layout, "First"));
        Assert.Equal(new[] { "RIGHT_B", "RIGHT_B" }, Values(layout, "Last"));
        Assert.Equal("Other", state.Report.Pages[0].Bands[1].DataSourceName);
    }
}
