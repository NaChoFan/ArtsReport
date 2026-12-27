using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Layout;

/// <summary>子带继承父计划记录及其关系源归属，不能拿另一个源的关系导航父行。</summary>
public sealed class ChildBandRelationContextTests
{
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"ParentId":1},{"ParentId":2}],"Other":[{"ParentId":999}],"Parents":[{"Id":1,"Name":"RIGHT_A"},{"Id":2,"Name":"RIGHT_B"}],"WrongParents":[{"Id":1,"Name":"DECOY_A"},{"Id":2,"Name":"DECOY_B"}]}}""";

    private static DesignerState Create(string? childSource, bool nested)
    {
        DesignerState state = new(); state.Report.DataSources.Clear();
        foreach (string name in new[] { "Rows", "Other", "Parents", "WrongParents" })
            state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ParentDataSourceName = "Parents", ChildDataSourceName = "Rows", ParentColumns = "Id", ChildColumns = "ParentId" });
        state.Report.DataRelations.Add(new() { Name = "Parent", ParentDataSourceName = "WrongParents", ChildDataSourceName = "Other", ParentColumns = "Id", ChildColumns = "ParentId" });
        var page = state.Report.Pages[0]; page.Bands.Clear(); page.Settings.Height = 40; page.Settings.TopMargin = 5; page.Settings.BottomMargin = 5;
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 20 });
        page.Bands.Add(new() { Name = "Child1", Kind = ReportBandKind.Child, ParentBandName = "Data1", DataSourceName = childSource, Height = 20,
            Components = nested ? [] : [new TextObject { Name = "Related", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        if (nested) page.Bands.Add(new() { Name = "Child2", Kind = ReportBandKind.Child, ParentBandName = "Child1", DataSourceName = "Other", Height = 20,
            Components = [new TextObject { Name = "Related", Width = 60, Height = 4, Text = "[Fields.Parent.Name]" }] });
        return state;
    }

    /// <summary>跨物理页时子带为空源名/异源名或多级子带，关联值都应从父记录源Rows导航。</summary>
    [Theory]
    [InlineData(null, false)][InlineData("Other", false)][InlineData("Other", true)]
    public async Task ChildRelationFollowsActualParentRowOwner(string? childSource, bool nested)
    {
        var state = Create(childSource, nested);
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
        Assert.Equal(nested ? 6 : 4, layout.Pages.Count);
        string[] values = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(component => component.SourceName == "Related").Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();
        Assert.Equal(new[] { "RIGHT_A", "RIGHT_B" }, values);
        Assert.True(await state.ApplyPreviewDataAsync(Payload)); string html = await state.PreviewHtmlAsync();
        Assert.Contains("RIGHT_A", html); Assert.Contains("RIGHT_B", html); Assert.DoesNotContain("DECOY", html);
        Assert.Equal(childSource, state.Report.Pages[0].Bands[1].DataSourceName); // 修运行归属，不重写模板用户配置。
        Assert.Null(context.CurrentRow); Assert.Null(context.CurrentDataSourceName);
    }

    /// <summary>虚拟父带没有源时，子带必须保留空归属，不回退到自己声明的Other源。</summary>
    [Theory]
    [InlineData(null)][InlineData("")]
    public async Task VirtualParentDoesNotBorrowChildSource(string? parentSource)
    {
        var state = Create("Other", false); state.Report.Pages[0].Bands[0].DataSourceName = parentSource;
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report);
        List<string?> sources = [];
        await new ReportLayoutEngine().LayoutAsync(state.Report, new() { ExecutionContext = context,
            EvaluateExpression = (_, execution) => { sources.Add(execution.CurrentDataSourceName); return "synthetic"; } });
        Assert.NotEmpty(sources); Assert.All(sources, source => Assert.Equal(parentSource, source));
        Assert.Null(context.CurrentDataSourceName);
    }
}
