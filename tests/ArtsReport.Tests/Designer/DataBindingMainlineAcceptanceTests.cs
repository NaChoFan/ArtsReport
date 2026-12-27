using System.Reflection;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer;

/// <summary>有限主线验收：真实架构/空数据→唯一设计草稿→插入/试算→产品保存重载→预览/Prepare→纠错重试。</summary>
public sealed class DataBindingMainlineAcceptanceTests
{
    private const string Row = """{"Receipt":{"Amount":3},"Marker":"SYNTHETIC_EXPLICIT_ONLY"}""";
    private const string Data = "{\"version\":1,\"dataSources\":{\"Rows\":[" + Row + "]}}";
    private const string Expression = "[Rows.Amount] + [Parameters.Config.Offset]";

    /// <summary>80mm合成单据经过三种真实文件格式闭环；每步严格核对实际值7、错误目标与隐私，不访问业务库/设备。</summary>
    [Theory]
    [InlineData("json")][InlineData("xml")][InlineData("frx")]
    public async Task SchemaDesignSaveReloadPreviewAndRepair(string extension)
    {
        using Report host = await Report.FromStringAsync("""
            {"name":"合成80mm凭证","parameters":[{"name":"Config","parameters":[{"name":"Offset","dataType":"Int32","defaultValue":"4"}]}],
            "pages":[{"settings":{"width":80,"height":180},"bands":[{"name":"Data1","kind":"Data","height":20}]}]}
            """);
        var source = host.RegisterDataSchema("Rows", [new() { Name = "Amount", Path = "Receipt.Amount", DataType = "Decimal", DisplayName = "金额" }]);
        Assert.False(source.Enabled); source.Enabled = true; source.Kind = ReportDataSourceKind.Sql; source.Query = "NEVER_EXECUTE";
        host.RegisterJsonData("Rows", "[]");
        Assert.Empty(Components(await host.PrepareAsync()));
        DesignerState emptyDraft = await DesignerRegisteredSchemaTests.OpenActualDraftAsync(host);
        var emptySource = Assert.Single(emptyDraft.Report.DataSources);
        Assert.Equal("Receipt.Amount", Assert.Single(emptySource.Fields).Path);
        Assert.Contains(DesignerExpressionCatalog.Build(emptyDraft.Report, "Rows"), candidate => candidate.Snippet == "[Rows.Amount]");

        await host.SetDesignerPreviewDataAsync(Data); var input = await ReadInputAsync(host);
        Assert.Equal(Data, input.Data); Assert.DoesNotContain("SYNTHETIC_EXPLICIT_ONLY", input.Template);
        DesignerState state = new(); await state.OpenTemplateWithPreviewDataAsync(input.Template, "report.artsreport.json", input.Data!);
        Assert.Null(state.ErrorMessage); var band = Assert.Single(state.Report.Pages[0].Bands); state.SelectBand(band);
        var openedSource = Assert.Single(state.Report.DataSources); state.AddDataFieldText(openedSource, Assert.Single(openedSource.Fields));
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent); Assert.Equal("Rows", band.DataSourceName);
        Assert.Equal("[Rows.Amount]", text.Expression);
        Assert.Contains(DesignerExpressionCatalog.Build(state.Report, "Rows"), item => item.Snippet == "[Parameters.Config.Offset]");
        state.CaptureEditSnapshot(); text.Expression = Expression; state.MarkChanged();
        Assert.Empty(DesignerExpressionReferences.Check(state.Report, "Rows", Expression));
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", Expression, Row);
        Assert.True(sample.Succeeded, sample.Error); Assert.Equal("7", sample.DisplayValue); Assert.Equal("7", HtmlValue(await state.PreviewHtmlAsync()));

        // 真正失败→选择实际问题组件→修正→再预览，不用“非空HTML”替代严格业务值。
        state.CaptureEditSnapshot(); text.Expression = "1 + * 2"; state.MarkChanged();
        Assert.Empty(await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_RUNTIME_COMPONENT_FAILED");
        state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
        state.CaptureEditSnapshot(); text.Expression = Expression; state.MarkChanged();
        Assert.Equal("7", HtmlValue(await state.PreviewHtmlAsync())); Assert.Null(state.ErrorMessage);
        string designed = await state.CaptureSavePointAsync(); Assert.DoesNotContain("SYNTHETIC_EXPLICIT_ONLY", designed);

        string target = Path.Combine(Path.GetTempPath(), $"artsreport-mainline-{Guid.NewGuid():N}.artsreport.{extension}");
        host.FileName = target;
        try
        {
            string savedPath = await SaveActualDesignerAsync(host, designed); Assert.Equal(target, savedPath); Assert.True(File.Exists(target));
            string saved = await File.ReadAllTextAsync(target); Assert.DoesNotContain("SYNTHETIC_EXPLICIT_ONLY", saved);
            Assert.True(await state.ConfirmFileSavedAsync(designed)); Assert.False(state.HasUnsavedChanges);
            // 保存提交了新模型，旧显式数据授权不能悄悄继续使用。
            await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(host));
            await host.SetDesignerPreviewDataAsync(Data); Assert.Equal(Data, (await ReadInputAsync(host)).Data);

            using Report reloaded = await Report.FromFileAsync(target);
            Assert.Equal(80d, reloaded.Document.Pages[0].Settings.Width);
            Assert.Equal(4, Assert.IsType<int>(reloaded.GetParameterValue("Config.Offset")));
            Assert.Equal("Receipt.Amount", Assert.Single(Assert.Single(reloaded.Document.DataSources).Fields).Path);
            reloaded.RegisterJsonData("Rows", "[" + Row + "]");
            Assert.Equal("7", LayoutValue(await reloaded.PrepareAsync()));
            reloaded.AllowScriptExecution = true; Assert.Equal("7", LayoutValue(await reloaded.PrepareAsync()));
            TextObject runtimeText = Assert.IsType<TextObject>(Assert.Single(reloaded.Document.Pages[0].Bands[0].Components));
            string? validExpression = runtimeText.Expression; runtimeText.Expression = "1 + * 2";
            await Assert.ThrowsAsync<ReportScriptException>(() => reloaded.PrepareAsync());
            var diagnostic = Assert.IsType<ReportPreparationDiagnostic>(reloaded.LastPreparationDiagnostic);
            Assert.Equal(runtimeText.Name, diagnostic.ComponentName); Assert.Equal("/Pages/0/Bands/0/Components/0", diagnostic.Path);
            runtimeText.Expression = validExpression; Assert.Equal("7", LayoutValue(await reloaded.PrepareAsync())); Assert.Null(reloaded.LastPreparationDiagnostic);
            Assert.Equal(saved, await File.ReadAllTextAsync(target)); // 运行纠错没调用保存，不能修改已有文件。

            DesignerState reopened = new(); await reopened.OpenTemplateWithPreviewDataAsync(saved, target, Data);
            Assert.Null(reopened.ErrorMessage); Assert.Equal("7", HtmlValue(await reopened.PreviewHtmlAsync()));
            Assert.DoesNotContain("SYNTHETIC_EXPLICIT_ONLY", await reopened.CaptureSavePointAsync());
        }
        finally { if (File.Exists(target)) File.Delete(target); } // 仅本用例创建的GUID临时文件；不触及ReportTemp。
    }

    /// <summary>复合显式表达式必须整体写入FRX正文；默认/自定义文本括号及普通格共用转换，不变成两段文字。</summary>
    [Theory]
    [InlineData("[,]", false)][InlineData("{,}", false)][InlineData("[,]", true)]
    public async Task FrxExplicitArithmeticRemainsOneExpression(string brackets, bool table)
    {
        using Report report = await Report.FromStringAsync("""
            {"parameters":[{"name":"Offset","dataType":"Int32","defaultValue":"4"}],
            "dataSources":[{"name":"Rows","enabled":true,"fields":[{"name":"Amount","dataType":"Decimal"}]}],
            "pages":[{"bands":[{"kind":"Data","dataSourceName":"Rows","height":20}]}]}
            """);
        const string arithmetic = "[Fields.Amount] + [Parameters.Offset]";
        ReportComponent component = table
            ? new TableObject { Width = 40, Height = 8, HeaderRowCount = 0, Rows = [new() { Cells = [new() { Expression = arithmetic }] }] }
            : new TextObject { Width = 40, Height = 8, Brackets = brackets, Expression = arithmetic };
        report.Document.Pages[0].Bands[0].Components.Add(component);
        string frx = await report.SaveToStringAsync("arithmetic.frx");
        var native = System.Xml.Linq.XDocument.Parse(frx);
        string expected = brackets == "{,}" ? "{[Rows.Amount] + [Parameters.Offset]}" : "[[Rows.Amount] + [Parameters.Offset]]";
        Assert.Equal(expected, (string?)Assert.Single(native.Descendants(table ? "TableCell" : "TextObject")).Attribute("Text"));
        using Report restored = await Report.FromStringAsync(frx, "arithmetic.frx");
        restored.RegisterJsonData("Rows", """[{"Amount":3}]""");
        foreach (bool scripting in new[] { false, true })
        {
            restored.AllowScriptExecution = scripting;
            object content = Assert.Single(Components(await restored.PrepareAsync())).Content!;
            string actual = table ? Assert.Single(Assert.Single(Assert.IsType<TableLayoutContent>(content).Rows).Cells).Text
                : Assert.IsType<TextLayoutContent>(content).Text;
            Assert.Equal("7", actual);
        }
    }

    private static IEnumerable<LayoutComponent> Components(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components);
    private static string LayoutValue(ReportLayoutDocument layout) => Assert.IsType<TextLayoutContent>(Assert.Single(Components(layout)).Content).Text;
    private static string HtmlValue(string html) => System.Net.WebUtility.HtmlDecode(Assert.Single(Regex.Matches(html,
        "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<Match>()).Groups["value"].Value);

    // 只调用已有产品配对入口及持久化入口，不为验收扩大公开API或伪造保存。
    private static async Task<(string Template, string? Data)> ReadInputAsync(Report report)
    {
        Task task = (Task)typeof(Report).GetMethod("GetDesignerInputAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(report, [CancellationToken.None])!;
        await task; object input = task.GetType().GetProperty("Result")!.GetValue(task)!;
        return ((string)input.GetType().GetProperty("TemplateContent")!.GetValue(input)!, (string?)input.GetType().GetProperty("PreviewDataContent")!.GetValue(input));
    }
    private static Task<string> SaveActualDesignerAsync(Report report, string content) =>
        (Task<string>)typeof(Report).GetMethod("SaveDesignerContentAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(report, [content, CancellationToken.None])!;
}
