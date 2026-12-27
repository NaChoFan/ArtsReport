using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证设计画布所见即所得视觉描述的样式合并与安全边界。</summary>
public sealed class DesignerComponentVisualBuilderTests
{
    /// <summary>画布视觉字号与边框随缩放，命名样式解析保持不变，旧重载和样式卡仍为100%且不改模板。</summary>
    [Theory]
    [InlineData(.5)] [InlineData(1)] [InlineData(1.5)] [InlineData(4)]
    public void CanvasZoomScalesResolvedFontAndBorderWithoutMutatingModel(double zoom)
    {
        ReportStyle style = new() { Name = "named", FontSize = 18, BorderLines = ReportBorderLines.Left, BorderWidth = 2 };
        TextObject text = new() { StyleName = style.Name };
        string css = DesignerComponentVisualBuilder.BuildBaseStyle(text, [style], zoom);
        Assert.Contains(FormattableString.Invariant($"font-size:{18 * zoom:0.###}pt"), css);
        Assert.Contains(FormattableString.Invariant($"border-left:{2 * zoom:0.###}px"), css);
        Assert.Contains("font-size:18pt", DesignerComponentVisualBuilder.BuildBaseStyle(text, [style]));
        Assert.Contains("font-size:18pt", DesignerComponentVisualBuilder.BuildReportStylePreview(style));
        Assert.Null(text.FontSize); Assert.Equal(18, style.FontSize); Assert.Equal(2, style.BorderWidth);
    }

    /// <summary>显式单格字体/四边留白/边线同步缩放；继承字体不重复乘比例，源码物理值不变。</summary>
    [Theory]
    [InlineData(.5)] [InlineData(1)] [InlineData(1.5)] [InlineData(4)]
    public void CellZoomScalesExplicitValuesButDoesNotDoubleScaleInheritance(double zoom)
    {
        TableCell cell = new() { FontSize = 12, Padding = new() { Top = 2, Right = 4, Bottom = 6, Left = 8 }, BorderLines = ReportBorderLines.Bottom, BorderWidth = 2 };
        string css = DesignerComponentVisualBuilder.BuildTableCellStyle(cell, zoom);
        Assert.Contains(FormattableString.Invariant($"font-size:{12 * zoom:0.###}pt"), css);
        Assert.Contains(FormattableString.Invariant($"padding:{2 * zoom}mm {4 * zoom}mm {6 * zoom}mm {8 * zoom}mm"), css);
        Assert.Contains(FormattableString.Invariant($"border-bottom:{2 * zoom:0.###}px"), css);
        Assert.Equal(2, cell.Padding.Top); Assert.Equal(12, cell.FontSize); Assert.Equal(2, cell.BorderWidth);
        cell.FontSize = null; Assert.DoesNotContain("font-size:", DesignerComponentVisualBuilder.BuildTableCellStyle(cell, zoom));
    }

    /// <summary>非法显示比例在输出CSS之前明确拒绝，不发布NaN/无穷或把错误吞成默认缩放。</summary>
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(5)]
    public void InvalidCanvasZoomFailsExplicitly(double zoom)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DesignerComponentVisualBuilder.BuildBaseStyle(new TextObject(), [], zoom));
        Assert.Throws<ArgumentOutOfRangeException>(() => DesignerComponentVisualBuilder.BuildTableCellStyle(new TableCell(), zoom));
    }

    /// <summary>验证样式库预览卡复用安全字体与颜色规则，不允许 CSS 注入。</summary>
    [Fact]
    public void ReportStylePreviewUsesSafeVisualValues()
    {
        ReportStyle style = new() { FontFamily = "Arial';display:none", FontSize = 16, Foreground = "red;display:none", Background = "#eeeeee", Bold = true, Italic = true, BorderLines = ReportBorderLines.Left, BorderColor = "#123456", BorderWidth = 2 };

        string css = DesignerComponentVisualBuilder.BuildReportStylePreview(style);

        Assert.DoesNotContain("display:none", css, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("font-size:16pt", css, StringComparison.Ordinal);
        Assert.Contains("color:#1f2328", css, StringComparison.Ordinal);
        Assert.Contains("background:#eeeeee", css, StringComparison.Ordinal);
        Assert.Contains("font-weight:700", css, StringComparison.Ordinal);
        Assert.Contains("font-style:italic", css, StringComparison.Ordinal);
        Assert.Contains("border-left:2px solid #123456", css, StringComparison.Ordinal);
    }

    /// <summary>验证关闭的样式分类不会遮蔽默认外观，而启用的命名边框会在组件未显式覆盖时继承。</summary>
    [Fact]
    public void VisualStyleRespectsApplySwitchesAndInheritsNamedBorder()
    {
        ReportStyle style = new() { Name = "边框", FontFamily = "Microsoft YaHei", FontSize = 18, Background = "#eeeeee", BorderLines = ReportBorderLines.Top | ReportBorderLines.Right, BorderColor = "#336699", BorderWidth = 1.5, ApplyFont = false, ApplyFill = false };
        TextObject text = new() { StyleName = "边框" };

        string css = DesignerComponentVisualBuilder.BuildBaseStyle(text, [style]);

        Assert.Contains("font-family:'Arial'", css, StringComparison.Ordinal);
        Assert.Contains("font-size:10pt", css, StringComparison.Ordinal);
        Assert.Contains("background:transparent", css, StringComparison.Ordinal);
        Assert.Contains("border-top:1.5px solid #336699", css, StringComparison.Ordinal);
        Assert.Contains("border-right:1.5px solid #336699", css, StringComparison.Ordinal);
    }

    /// <summary>验证命名样式先应用、组件内联值再覆盖，并输出四边独立边框。</summary>
    [Fact]
    public void VisualStyleMergesNamedAndInlineFormatting()
    {
        ReportStyle style = new() { Name = "标题", FontFamily = "Microsoft YaHei", FontSize = 16, Foreground = "#112233", Background = "#eeeeee", Bold = true };
        TextObject text = new()
        {
            StyleName = "标题",
            FontSize = 18,
            Foreground = "#abcdef",
            Italic = true,
            BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom,
            BorderColor = "#445566",
            BorderWidth = 2,
        };

        string css = DesignerComponentVisualBuilder.BuildBaseStyle(text, [style]);

        Assert.Contains("Microsoft YaHei", css, StringComparison.Ordinal);
        Assert.Contains("font-size:18pt", css, StringComparison.Ordinal);
        Assert.Contains("color:#abcdef", css, StringComparison.Ordinal);
        Assert.Contains("font-weight:700", css, StringComparison.Ordinal);
        Assert.Contains("font-style:italic", css, StringComparison.Ordinal);
        Assert.Contains("border-left:2px solid #445566", css, StringComparison.Ordinal);
        Assert.Contains("border-top:none", css, StringComparison.Ordinal);
        Assert.Contains("border-bottom:2px solid #445566", css, StringComparison.Ordinal);
    }

    /// <summary>验证模板颜色和字体不能通过分号或脚本协议注入画布样式。</summary>
    [Fact]
    public void VisualStyleRejectsUnsafeCssValues()
    {
        TextObject text = new() { FontFamily = "Arial';display:none", Foreground = "red;display:none", Background = "url(javascript:alert(1))" };

        string css = DesignerComponentVisualBuilder.BuildBaseStyle(text, []);

        Assert.DoesNotContain("display:none", css, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript", css, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("color:#1f2328", css, StringComparison.Ordinal);
        Assert.Contains("background:transparent", css, StringComparison.Ordinal);
    }

    /// <summary>验证文本对齐、换行、行高和旋转直接反映在设计期内容层。</summary>
    [Fact]
    public void TextVisualStyleReflectsLayoutProperties()
    {
        TextObject text = new() { HorizontalAlignment = TextHorizontalAlignment.Right, VerticalAlignment = TextVerticalAlignment.Bottom, WordWrap = false, LineHeight = 1.5, Angle = 90 };

        string css = DesignerComponentVisualBuilder.BuildTextStyle(text);

        Assert.Contains("text-align:right", css, StringComparison.Ordinal);
        Assert.Contains("justify-content:flex-end", css, StringComparison.Ordinal);
        Assert.Contains("align-items:flex-end", css, StringComparison.Ordinal);
        Assert.Contains("white-space:pre", css, StringComparison.Ordinal);
        Assert.Contains("line-height:1.5", css, StringComparison.Ordinal);
        Assert.Contains("rotate(90deg)", css, StringComparison.Ordinal);
    }

    /// <summary>验证富文本只显示安全纯文本，表达式和表格单元格绑定保持优先。</summary>
    [Fact]
    public void VisualTextUsesExpressionsAndStripsRichMarkup()
    {
        RichTextObject richText = new() { Content = "<b>合计</b>&amp;<script>alert(1)</script>" };
        TableCell cell = new() { Text = "静态", Expression = "[Fields.Amount]" };

        Assert.Equal("合计&alert(1)", DesignerComponentVisualBuilder.GetDisplayText(richText));
        Assert.Equal("[Fields.Amount]", DesignerComponentVisualBuilder.GetCellText(cell));
    }

    /// <summary>验证浏览器画布仅直接加载受支持的图片协议。</summary>
    [Theory]
    [InlineData("data:image/png;base64,AA==", true)]
    [InlineData("https://example.test/image.png", true)]
    [InlineData("blob:preview-id", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("C:\\temp\\secret.png", false)]
    public void PictureSourceAllowsOnlySafeBrowserProtocols(string source, bool expected)
    {
        Assert.Equal(expected, DesignerComponentVisualBuilder.GetSafePictureSource(source) is not null);
    }

    /// <summary>验证邮编预览按 FastReport 段参数生成网格，并过滤非数字及补齐空段。</summary>
    [Fact]
    public void ZipCodePreviewReflectsSegmentGeometryAndNumericText()
    {
        ZipCodeObject zipCode = new() { Text = "A12-34", SegmentCount = 6, SegmentWidth = 5, Spacing = 9 };

        string css = DesignerComponentVisualBuilder.BuildZipCodeGridStyle(zipCode);
        IReadOnlyList<string> segments = DesignerComponentVisualBuilder.GetZipCodePreviewSegments(zipCode);

        Assert.Contains("repeat(6", css, StringComparison.Ordinal);
        Assert.Contains("column-gap:15.12px", css, StringComparison.Ordinal);
        Assert.Equal(["1", "2", "3", "4", "", ""], segments);
    }
}
