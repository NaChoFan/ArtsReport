using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>富文本错误位置来自实际Content求值点，不把RTF源偏移误称为显示文字偏移。</summary>
public sealed class DesignerRuntimeRichTextTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";

    private static (DesignerState State, RichTextObject Rich, int Character) Create(bool rtf, bool html = true)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        string content = rtf ? "{\\rtf1\\ansi 🙂前缀[1+1]中间[UnsupportedRuntime(1)]}" : "<b>🙂前缀[1+1]</b>中间[UnsupportedRuntime(1)]";
        RichTextObject rich = new() { Name = "RuntimeRich", Width = 90, Height = 15, IsRtf = rtf, IsHtml = html, Content = content };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 25,
            Components = [new ContainerObject { Name = "Box", Width = 100, Height = 22, Components = [rich] }] });
        return (state, rich, content.IndexOf("[UnsupportedRuntime", StringComparison.Ordinal) + 1);
    }

    /// <summary>七格式HTML/RTF正文失败都保留真实源Content的第二片段及UTF-16起点，保存点不含诊断。</summary>
    [Theory]
    [InlineData("HTML", false)][InlineData("PDF", false)][InlineData("XLSX", false)][InlineData("DOCX", false)]
    [InlineData("CSV", false)][InlineData("SVG", false)][InlineData("PNG", false)]
    [InlineData("HTML", true)][InlineData("PDF", true)][InlineData("XLSX", true)][InlineData("DOCX", true)]
    [InlineData("CSV", true)][InlineData("SVG", true)][InlineData("PNG", true)]
    public async Task SevenFormatsKeepRawContentFragment(string format, bool rtf)
    {
        var (state, rich, character) = Create(rtf); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result); var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains($"RuntimeRich/Content/表达式2/字符{character}/运行时表达式", issue.Path);
        Assert.DoesNotContain("UnsupportedRuntime", issue.Message); state.SelectValidationIssue(issue); Assert.Same(rich, state.SelectedComponent);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>显式Expression覆盖错误正文，不给未参与运行的Content制造片段诊断。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ExplicitExpressionOverridesBody(bool rtf)
    {
        var (state, rich, _) = Create(rtf); rich.Expression = "1+2";
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>纯文本也按源Content定位；重新建立同ID组件不能借旧目标。</summary>
    [Fact]
    public async Task PlainTextAndReplacementKeepOwnership()
    {
        var (state, rich, character) = Create(false, html: false); await state.PreviewHtmlAsync();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains($"Content/表达式2/字符{character}", issue.Path);
        var container = Assert.IsType<ContainerObject>(state.Report.Pages[0].Bands[0].Components[0]);
        container.Components[0] = new RichTextObject { Id = rich.Id, Name = rich.Name, Content = rich.Content, Width = 90, Height = 15 };
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedComponent);
    }

    /// <summary>HTML/RTF观察器都保留单次求值、源位置和原异常；片段先于组件通知。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ObserverKeepsIdentityOrderAndEvaluationCount(bool rtf)
    {
        var (state, rich, _) = Create(rtf); rich.Content = rtf ? "{\\rtf1 A[first]B[second]}" : "<b>A[first]</b>B[second]";
        int evaluated = 0; List<string> calls = []; InvalidOperationException original = new("synthetic-only");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            EvaluateExpression = (_, _) => ++evaluated == 1 ? "ok" : throw original,
            RichTextExpressionFailure = (owner, position, failure) =>
            { Assert.Same(rich, owner); Assert.Equal((1, rich.Content.IndexOf("[second]", StringComparison.Ordinal)), position); Assert.Same(original, failure); calls.Add("fragment"); },
            ComponentFailure = (_, failure) => { Assert.Same(original, failure); calls.Add("component"); },
        }));
        Assert.Same(original, error); Assert.Equal(2, evaluated);
        Assert.Equal(new[] { "fragment", "component", "component" }, calls); // 实际富文本与外层Container各通知一次。
    }

    /// <summary>HTML/RTF正文取消均不发送富文本失败通知。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task CancellationDoesNotNotify(bool rtf)
    {
        var (state, _, _) = Create(rtf); int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(state.Report, new()
        { EvaluateExpression = (_, _) => throw new OperationCanceledException(), RichTextExpressionFailure = (_, _, _) => calls++ }));
        Assert.Equal(0, calls);
    }

    /// <summary>RTF旧正则只求值最内层方括号，不能为了定位静默改成HTML最外层解析。</summary>
    [Fact]
    public async Task RtfKeepsExistingInnerBracketPolicy()
    {
        var (state, rich, _) = Create(true); rich.Content = "{\\rtf1 [UnsupportedRuntime([1+1])]}";
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }
}
