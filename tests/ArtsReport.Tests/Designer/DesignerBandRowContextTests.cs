using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer;

/// <summary>用正式JSON/布局/HTML验证非DataBand的实际行来源，不凭Band数据源名承诺独立取数。</summary>
public sealed class DesignerBandRowContextTests
{
    private const string Payload = """{"version":1,"dataSources":{"Rows":[{"Name":"FIRST_ROW","Group":"G"},{"Name":"LAST_ROW","Group":"G"}],"Other":[{"Name":"WRONG_OTHER","Group":"X"}]}}""";

    private static DesignerState Create()
    {
        DesignerState state = new();
        state.Report.DataSources.Clear();
        foreach (string name in new[] { "Rows", "Other" })
            state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行",
                Fields = [new() { Name = "Name" }, new() { Name = "Group" }] });
        var page = state.Report.Pages[0];
        page.Bands.Clear();
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 10,
            Components = [Text("Detail", "D:")] });
        return state;
    }

    private static TextObject Text(string name, string prefix) => new() { Name = name, Width = 70, Height = 8, Text = prefix + "[Fields.Name]" };

    private static async Task<ReportLayoutDocument> LayoutAsync(DesignerState state)
    {
        var context = await ReportPreviewData.Parse(state.Report, Payload).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        return await new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }

    private static string[] Values(ReportLayoutDocument layout, string component) => layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Where(item => item.SourceName == component).Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text).ToArray();

    /// <summary>单页标题、汇总、页眉页脚及叠加的源名不意味着读取该表首行，诊断给出参数/汇总替代建议。</summary>
    [Theory]
    [InlineData(ReportBandKind.ReportTitle)]
    [InlineData(ReportBandKind.ReportSummary)]
    [InlineData(ReportBandKind.PageHeader)]
    [InlineData(ReportBandKind.PageFooter)]
    [InlineData(ReportBandKind.Overlay)]
    public async Task NamedSourceDoesNotGiveSingleBandsAnIndependentRow(ReportBandKind kind)
    {
        var state = Create();
        state.Report.Pages[0].Bands.Add(new() { Name = "Single", Kind = kind, Height = 10, DataSourceName = "Other", Components = [Text("SingleText", "S:")] });
        var layout = await LayoutAsync(state);
        Assert.Equal(["S:"], Values(layout, "SingleText"));
        state.ValidateReport();
        var warning = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
        Assert.Contains("参数", warning.Message);
        Assert.DoesNotContain("WRONG_OTHER", string.Join('|', Values(layout, "SingleText")));
        Assert.True(await state.ApplyPreviewDataAsync(Payload));
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("FIRST_ROW", html);
        Assert.DoesNotContain("WRONG_OTHER", html);
    }

    /// <summary>子带复用父计划当前行；即使自身名为Other也不能把同名字段替换成Other的行。</summary>
    [Fact]
    public async Task ChildUsesParentRowsNotItsNamedSourceRows()
    {
        var state = Create();
        state.Report.Pages[0].Bands.Add(new() { Name = "Child1", Kind = ReportBandKind.Child, ParentBandName = "Data1",
            DataSourceName = "Other", Height = 10, Components = [Text("ChildText", "C:")] });
        Assert.Equal(["C:FIRST_ROW", "C:LAST_ROW"], Values(await LayoutAsync(state), "ChildText"));
        state.ValidateReport();
        Assert.Contains(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED" && item.Message.Contains("父带"));
        Assert.True(await state.ApplyPreviewDataAsync(Payload));
        Assert.DoesNotContain("WRONG_OTHER", await state.PreviewHtmlAsync());
    }

    /// <summary>组头/组尾取组内首/末行，自己的源名不改变简单字段所属记录。</summary>
    [Fact]
    public async Task GroupUsesFirstAndLastPlannedRows()
    {
        var state = Create();
        state.Report.Pages[0].Bands.Add(new() { Name = "Group1", Kind = ReportBandKind.GroupHeader, GroupExpression = "[Fields.Group]",
            DataSourceName = "Other", Height = 10, Components = [Text("GroupFirst", "H:")] });
        state.Report.Pages[0].Bands.Add(new() { Name = "GroupEnd", Kind = ReportBandKind.GroupFooter, GroupHeaderName = "Group1",
            DataSourceName = "Other", Height = 10, Components = [Text("GroupLast", "F:")] });
        var layout = await LayoutAsync(state);
        Assert.Equal(["H:FIRST_ROW"], Values(layout, "GroupFirst"));
        Assert.Equal(["F:LAST_ROW"], Values(layout, "GroupLast"));
        state.ValidateReport();
        Assert.Equal(2, state.ValidationIssues.Count(item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED" && item.Message.Contains("首行/末行")));
        Assert.True(await state.ApplyPreviewDataAsync(Payload));
        Assert.DoesNotContain("WRONG_OTHER", await state.PreviewHtmlAsync());
    }
}
