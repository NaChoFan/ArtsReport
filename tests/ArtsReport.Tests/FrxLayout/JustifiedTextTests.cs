using System.Text;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>覆盖从空白设计、模板往返到固定折行的两端对齐及打印。</summary>
public sealed class JustifiedTextTests
{
    /// <summary>在空白画布上设置两端对齐，撤销、重做、重开及预览均应保留可编辑值。</summary>
    /// <param name="fileName">设计器用于选择读写器的文件名。</param>
    /// <returns>验证三种模板往返和实际预览的任务。</returns>
    [Theory]
    [InlineData("notes.frx")]
    [InlineData("notes.artsreport.json")]
    [InlineData("notes.artsreport.xml")]
    public async Task BlankDesignerPreservesJustifiedParagraph(string fileName)
    {
        DesignerState state = new();
        state.NewBlankReport();
        state.AddText();
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(text, "This is a long paragraph with several words on every line.");
        state.SetSelectedTextHorizontalAlignment(TextHorizontalAlignment.Justify);
        Assert.Contains("text-align:justify;", DesignerComponentVisualBuilder.BuildTextStyle(text), StringComparison.Ordinal);
        await state.UndoAsync();
        var previous = Assert.IsType<TextObject>(Assert.Single(state.Report.Pages[0].Bands.SelectMany(band => band.Components)));
        Assert.Equal(TextHorizontalAlignment.Left, previous.HorizontalAlignment);
        await state.RedoAsync();

        string saved = await state.SaveTemplateAsync(fileName);
        Assert.Null(state.ErrorMessage);
        if (fileName.EndsWith(".frx", StringComparison.Ordinal))
            Assert.Contains("HorzAlign=\"Justify\"", saved, StringComparison.Ordinal);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(saved, fileName);
        Assert.Null(reopened.ErrorMessage);
        var result = Assert.IsType<TextObject>(Assert.Single(reopened.Report.Pages[0].Bands.SelectMany(band => band.Components)));
        Assert.Equal(TextHorizontalAlignment.Justify, result.HorizontalAlignment);
        Assert.Contains("text-align:justify;", await reopened.PreviewHtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>显式换行、空段及裁剪后不再匹配的行不允许被错误伸展。</summary>
    [Fact]
    public void SoftLineBreaksRespectParagraphBoundariesAndTrimming()
    {
        Assert.Equal(new[] { true, false, false, false, true, false },
            MeasuredTextLineBreaker.GetSoftLineBreaks("a b c\r\n\nx y\r甲乙丙丁", ["a b ", "c", "", "x y", "甲乙", "丙丁"]));
        Assert.Equal(new[] { false, false }, MeasuredTextLineBreaker.GetSoftLineBreaks("a b cd", ["a b ", "c…"]));
    }

    /// <summary>固定行的 HTML 只拉伸段落中间的视觉行，编码文字后再输出，不把用户输入作为标记。</summary>
    /// <returns>核对 HTML 行样式和段尾文本的任务。</returns>
    [Fact]
    public async Task HtmlStretchesOnlyMeasuredSoftBreaks()
    {
        var component = CreateComponent();
        ReportLayoutDocument layout = new()
        {
            Pages = [new() { PageNumber = 1, Width = 80, Height = 55, Bands = [new() { Components = [component] }] }],
        };
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(output.Content);
        Assert.Contains("text-align:justify;", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("text-align-last:justify;", StringSplitOptions.None).Length);
        Assert.Contains("AB CD </span>\nEF GH\n&lt;X&gt;", html, StringComparison.Ordinal);
    }

    /// <summary>在实际 PDF 绘图入口测量墨迹。第一行右端应贴近内框，显式换行前的第二行应保留自然宽度。</summary>
    [Fact]
    public void PdfDrawsExpandedWordsAndNaturalParagraphEnd()
    {
        using SKBitmap bitmap = new(240, 155);
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(SKColors.White);
        SkiaPdfWriter.DrawComponent(canvas, CreateComponent(), SKPoint.Empty);
        int[] RightEdge(int y) => Enumerable.Range(0, bitmap.Width)
            .Where(x => Enumerable.Range(y, 23).Any(row => bitmap.GetPixel(x, row).Red < 160)).ToArray();
        Assert.InRange(RightEdge(0).Max(), 159, 171);
        Assert.InRange(RightEdge(28).Max(), 12, 80);
    }

    /// <summary>构造两段固定折行文字，第一段的末行使用显式 CRLF，第二段含 HTML 特殊字符。</summary>
    /// <returns>宽六十毫米、行距十毫米的独立布局组件。</returns>
    private static LayoutComponent CreateComponent() => new()
    {
        FontFamily = "Arial", FontSize = 10, Bounds = new(0, 0, 60, 40),
        Content = new TextLayoutContent
        {
            Text = "AB CD EF GH\r\n<X>", WordWrap = true, HorizontalAlignment = TextHorizontalAlignment.Justify,
            MeasuredLines = ["AB CD ", "EF GH", "<X>"], FixedLineHeight = 10,
        },
    };
}
