using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>跨页实证固定非DataBand当前行边界，不把分页时机读到的记录误称本页首/末记录。</summary>
public sealed class DesignerCrossPageRowContextTests
{
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"Name":"ROW_A","Group":"G"},{"Name":"ROW_B","Group":"G"},{"Name":"ROW_C","Group":"G"}],"Other":[{"Name":"WRONG_OTHER","Group":"X"}]}}""";

    private static DesignerState Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear();
        foreach (string name in new[] { "Rows", "Other" }) state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql,
            Query = "不执行", Fields = [new() { Name = "Name" }, new() { Name = "Group" }] });
        var page = state.Report.Pages[0]; page.Bands.Clear();
        page.Settings.Height = 50; page.Settings.TopMargin = 5; page.Settings.BottomMargin = 5;
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 20, Components = [Text("Detail", "D:")] });
        return state;
    }

    private static TextObject Text(string name, string prefix) => new() { Name = name, Width = 60, Height = 4, Text = prefix + "[Fields.Name]" };

    private static async Task<ReportLayoutDocument> LayoutAsync(DesignerState state)
    {
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        return await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }

    private static string[] Values(ReportLayoutDocument layout, string component) => layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Where(item => item.SourceName == component).Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text).ToArray();

    /// <summary>自然分页的页头/叠加取触发新页的当前行，上一页页脚也可能看到该行；最终提交页脚上下文为空。</summary>
    [Fact]
    public async Task PageDecorationsUsePaginationTimingNotNamedSource()
    {
        var state = Create(); var page = state.Report.Pages[0];
        foreach (var (kind, name, prefix) in new[] { (ReportBandKind.PageHeader, "Header", "H:"), (ReportBandKind.PageFooter, "Footer", "F:"), (ReportBandKind.Overlay, "Overlay", "O:") })
            page.Bands.Add(new() { Name = name, Kind = kind, DataSourceName = "Other", Height = kind == ReportBandKind.Overlay ? 0 : 5, Components = [Text(name + "Text", prefix)] });
        var layout = await LayoutAsync(state); Assert.Equal(3, layout.Pages.Count);
        Assert.Equal(new[] { "D:ROW_A", "D:ROW_B", "D:ROW_C" }, Values(layout, "Detail"));
        Assert.Equal(new[] { "H:", "H:ROW_B", "H:ROW_C" }, Values(layout, "HeaderText"));
        Assert.Equal(new[] { "O:", "O:ROW_B", "O:ROW_C" }, Values(layout, "OverlayText"));
        Assert.Equal(new[] { "F:ROW_B", "F:ROW_C", "F:" }, Values(layout, "FooterText"));
        state.ValidateReport(); Assert.Equal(3, state.ValidationIssues.Count(item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED"));
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.NotEmpty(html); Assert.Contains("F:ROW_B", html); Assert.DoesNotContain("WRONG_OTHER", html); Assert.Null(state.ErrorMessage);
    }

    /// <summary>重复组头在新页用本次计划当前行，不重新取组首；最后组尾仍用组末计划行。</summary>
    [Fact]
    public async Task RepeatedGroupHeaderUsesCurrentPlannedRow()
    {
        var state = Create(); var page = state.Report.Pages[0]; page.Settings.Height = 45;
        page.Bands.Add(new() { Name = "Group1", Kind = ReportBandKind.GroupHeader, DataSourceName = "Other", Height = 5,
            GroupExpression = "[Fields.Group]", RepeatOnEveryPage = true, Components = [Text("GroupFirst", "G:")] });
        page.Bands.Add(new() { Name = "GroupEnd", Kind = ReportBandKind.GroupFooter, GroupHeaderName = "Group1", DataSourceName = "Other", Height = 5,
            Components = [Text("GroupLast", "E:")] });
        var layout = await LayoutAsync(state); Assert.Equal(3, layout.Pages.Count);
        Assert.Equal(new[] { "G:ROW_A", "G:ROW_B", "G:ROW_C" }, Values(layout, "GroupFirst"));
        Assert.Equal(new[] { "E:ROW_C" }, Values(layout, "GroupLast"));
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.Contains("G:ROW_C", html); Assert.DoesNotContain("WRONG_OTHER", html);
    }

    /// <summary>父带和子带分到不同物理页后，子带仍使用父计划行，不按自身Other源独立取数。</summary>
    [Fact]
    public async Task ChildOnNextPhysicalPageKeepsParentRecord()
    {
        var state = Create(); var page = state.Report.Pages[0]; page.Settings.Height = 40;
        page.Bands.Add(new() { Name = "Child1", Kind = ReportBandKind.Child, ParentBandName = "Data1", DataSourceName = "Other", Height = 20,
            Components = [Text("ChildText", "C:")] });
        var layout = await LayoutAsync(state); Assert.Equal(6, layout.Pages.Count);
        Assert.Equal(new[] { "C:ROW_A", "C:ROW_B", "C:ROW_C" }, Values(layout, "ChildText"));
        for (int index = 0; index < 3; index++)
        {
            Assert.Contains(layout.Pages[index * 2].Bands, band => band.SourceName == "Data1");
            Assert.Contains(layout.Pages[index * 2 + 1].Bands, band => band.SourceName == "Child1");
        }
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.Contains("C:ROW_C", html); Assert.DoesNotContain("WRONG_OTHER", html);
    }

    /// <summary>页脚Count使用本页已成功输出的数据行范围，而非可能指向下一行的CurrentRow。</summary>
    [Fact]
    public async Task PageFooterCountUsesCompletedPageRows()
    {
        var state = Create(); state.Report.Pages[0].Bands.Add(new() { Name = "Footer", Kind = ReportBandKind.PageFooter,
            DataSourceName = "Other", Height = 5, Components = [new TextObject { Name = "PageCount", Width = 50, Height = 4, Expression = "[Count()]" }] });
        var layout = await LayoutAsync(state); Assert.Equal(3, layout.Pages.Count);
        Assert.Equal(new[] { "1", "1", "1" }, Values(layout, "PageCount"));
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }
}
