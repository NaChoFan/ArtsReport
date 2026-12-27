using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>正文片段运行位置来自实际求值回调，不重复求值、不把临时Text误归属到画布。</summary>
public sealed class DesignerRuntimeFragmentTests
{
    private static (DesignerState State, TextObject Text, int Character) Create(string brackets = "[,]", bool nested = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        var (open, close) = ReportTextExpressionParser.ResolveDelimiters(brackets);
        string bad = open + "UnsupportedRuntime([Fields.Name])" + close;
        TextObject text = new() { Name = "FragmentText", Width = 90, Height = 8, Brackets = brackets, Text = "🙂'前缀" + open + "1+1" + close + "中间" + bad };
        ReportBand band = new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 20 };
        band.Components.Add(nested ? new ContainerObject { Name = "Box", Width = 100, Height = 18, Components = [text] } : text);
        page.Bands.Add(band);
        return (state, text, text.Text.IndexOf(bad, StringComparison.Ordinal) + 1);
    }

    /// <summary>七格式使用同一实际外层片段序号和UTF-16起点，内层Fields不算新的正文片段。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsLocateSecondActualFragment(string format)
    {
        var (state, text, character) = Create();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_RUNTIME_COMPONENT_FAILED");
        Assert.Contains($"Text/表达式2/字符{character}/运行时表达式", issue.Path);
        Assert.DoesNotContain("UnsupportedRuntime", issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
    }

    /// <summary>多字符/相同/自定义分隔符与嵌套组件遵循正式Core扫描结果。</summary>
    [Theory]
    [InlineData("[,]")][InlineData("{,}")][InlineData("<%,%>")][InlineData("|,|")]
    public async Task CustomDelimitersAndNestedTextKeepActualPosition(string brackets)
    {
        var (state, text, character) = Create(brackets, nested: true);
        await state.PreviewHtmlAsync();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_RUNTIME_COMPONENT_FAILED");
        Assert.Contains($"Text/表达式2/字符{character}/", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
    }

    /// <summary>显式Expression覆盖正文或关闭表达式后，不对未参与运行的正文制造片段错误。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ExplicitAndDisabledPoliciesDoNotInventFragmentFailure(bool disabled)
    {
        var (state, text, _) = Create();
        text.Expression = "1+2"; text.AllowExpressions = !disabled;
        Assert.NotEmpty(await state.PreviewHtmlAsync());
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_RUNTIME_COMPONENT_FAILED");
    }

    /// <summary>片段观察器不重复求值，零基序号/字符准确，原异常实例继续传播。</summary>
    [Fact]
    public async Task ObserverKeepsOriginalErrorAndSingleEvaluation()
    {
        TextObject text = new() { Width = 90, Height = 8, Text = "A[first]B[second]" };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10, Components = [text] }] }] };
        int evaluated = 0, observed = 0; InvalidOperationException original = new("synthetic-only");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => ++evaluated == 1 ? "ok" : throw original,
            TextExpressionFailure = (source, ordinal, character, failure) =>
            { observed++; Assert.Same(text, source); Assert.Equal(1, ordinal); Assert.Equal(text.Text.IndexOf("[second]", StringComparison.Ordinal), character); Assert.Same(original, failure); },
        }));
        Assert.Same(original, error); Assert.Equal(2, evaluated); Assert.Equal(1, observed);
    }

    /// <summary>正文求值取消不触发片段失败通知，保留取消行为。</summary>
    [Fact]
    public async Task CancellationDoesNotNotifyFragment()
    {
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10,
            Components = [new TextObject { Width = 50, Height = 8, Text = "[cancel]" }] }] }] };
        int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => throw new OperationCanceledException(), TextExpressionFailure = (_, _, _, _) => calls++,
        }));
        Assert.Equal(0, calls);
    }
}
