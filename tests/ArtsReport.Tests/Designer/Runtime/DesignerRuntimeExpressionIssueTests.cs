using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>真实基础求值器错误必须保留组件定位，旧报告/旧数据的失败不能定位新对象；不是全部运行时错误捕获器。</summary>
public sealed class DesignerRuntimeExpressionIssueTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";

    private static (DesignerState State, TextObject Text) Create(bool nested = false, bool inline = false, IReportTextMeasurer? measurer = null)
    {
        DesignerState state = new(measurer); state.Report.DataSources.Clear();
        var page = state.Report.Pages[0]; page.Bands.Clear();
        TextObject text = new() { Name = "RuntimeText", Width = 60, Height = 8,
            Expression = inline ? null : "UnsupportedRuntime(1)", Text = inline ? "前缀{UnsupportedRuntime(1)}" : "", Brackets = "{,}" };
        ReportBand band = new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 20 };
        if (nested) band.Components.Add(new ContainerObject { Name = "Box", Width = 90, Height = 18, Components = [text] });
        else band.Components.Add(text);
        page.Bands.Add(band); state.SelectBand(band);
        return (state, text);
    }

    /// <summary>所有正式预览/导出布局共用错误捕获，失败不产生下载结果，问题能选择真实文本组件。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task FailedLayoutLocatesCurrentComponent(string format)
    {
        var (state, text) = Create();
        string before = await state.CaptureSavePointAsync();
        string output = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, output);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Equal(text.Id, issue.ObjectId); Assert.Contains("组件/RuntimeText/运行时表达式", issue.Path);
        Assert.DoesNotContain("UnsupportedRuntime", issue.Message);
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>嵌套组件的内层归属优先，内嵌自定义分隔符也定位真实文本，而不是外层容器。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task NestedAndInlineErrorsKeepDeepestCurrentTarget(bool inline)
    {
        var (state, text) = Create(nested: true, inline: inline);
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
    }

    /// <summary>下一次尝试成功会撤下旧运行问题，编辑和新建也撤销旧按钮定位，诊断不进入撤销快照。</summary>
    [Fact]
    public async Task RetryAndDocumentChangeRetireOldFailure()
    {
        var (state, text) = Create(); await state.PreviewHtmlAsync();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        text.Expression = "1+2"; // 直接模型修改也由下一次布局尝试撤旧问题，正式UI编辑另走MarkChanged。
        Assert.NotEmpty(await state.PreviewHtmlAsync());
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedComponent);
        text.Expression = "UnsupportedRuntime(1)"; await state.PreviewHtmlAsync();
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
        await state.PreviewHtmlAsync();
        issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        state.NewReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedComponent);
    }

    /// <summary>字体准备期间报告被切换时，应在新报告取数之前世代拒绝，不进入新SQL源或发布旧组件问题。</summary>
    [Fact]
    public async Task SwitchedDuringPreparationStopsBeforeResolvingNewReport()
    {
        PreparationHook hook = new(); var (state, _) = Create(measurer: hook);
        hook.Action = () => { state.NewReport(); state.Report.DataSources.Clear(); state.Report.DataSources.Add(new() { Name = "UnconfiguredSql", Kind = ReportDataSourceKind.Sql, Query = "不得执行" }); };
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.Contains("报告或预览数据授权已变化", state.ErrorMessage);
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>仅测试准备阶段切换，不测设备字体或外部资源。</summary>
    private sealed class PreparationHook : IReportTextMeasurer, IReportTextMeasurerPreparation
    {
        internal Action? Action { get; set; }
        public Task PrepareAsync(CancellationToken cancellationToken = default) { Action?.Invoke(); return Task.CompletedTask; }
        public Task PrepareAsync(ReportDocument report, CancellationToken cancellationToken = default) => PrepareAsync(cancellationToken);
        public double MeasureWidth(string text, LayoutComponent style) => text.Length;
    }
}
