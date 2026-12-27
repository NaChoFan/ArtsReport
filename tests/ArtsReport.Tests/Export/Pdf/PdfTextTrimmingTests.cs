using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>验证PDF实际水平裁剪策略、Unicode边界和生产绘制像素，不以PDF文件头代替省略行为。</summary>
public sealed class PdfTextTrimmingTests
{
    /// <summary>省略号本身放不下时输出空文本，不能依靠画布裁剪绘制残缺标记。</summary>
    [Fact]
    public void TooNarrowForEllipsisProducesNoPartialMarker()
        => Assert.Equal(string.Empty, SkiaPdfWriter.TrimTextElements("ABCDE", 1,
            TextTrimming.EllipsisCharacter, candidate => candidate == "…" ? 2 : candidate.Length));

    /// <summary>字符裁剪不拆组合附加符或emoji序列；单词模式仅以空白分词，过窄时不绘制半个省略号。</summary>
    [Theory]
    [InlineData("ABCDE", 3, TextTrimming.None, "ABCDE")]
    [InlineData("ABCDE", 3, TextTrimming.Character, "ABC")]
    [InlineData("ABCDE", 3, TextTrimming.EllipsisCharacter, "AB…")]
    [InlineData("AB CDEF", 4, TextTrimming.Word, "AB")]
    [InlineData("AB CDEF", 4, TextTrimming.EllipsisWord, "AB…")]
    [InlineData("ABCDE", 3, TextTrimming.Word, "")]
    [InlineData("ABCDE", 3, TextTrimming.EllipsisWord, "…")]
    [InlineData("A😀éBCD", 4, TextTrimming.EllipsisCharacter, "A😀é…")]
    [InlineData("A👨‍👩‍👧‍👦BCD", 3, TextTrimming.Character, "A👨‍👩‍👧‍👦B")]
    [InlineData("ABCDE", 0, TextTrimming.EllipsisCharacter, "")]
    [InlineData("AB", 2, TextTrimming.EllipsisCharacter, "AB")]
    [InlineData("A  BCD", 3, TextTrimming.Character, "A  ")]
    public void TrimmingPreservesTextElementBoundaries(string text, float width, TextTrimming mode, string expected)
        => Assert.Equal(expected, SkiaPdfWriter.TrimTextElements(text, width, mode,
            candidate => StringInfo.ParseCombiningCharacters(candidate).Length));

    /// <summary>三种水平对齐下生产绘制的省略文字必须与明确裁剪结果像素一致，且与旧直接裁剪输出不同。</summary>
    [Theory]
    [InlineData(TextHorizontalAlignment.Left)]
    [InlineData(TextHorizontalAlignment.Center)]
    [InlineData(TextHorizontalAlignment.Right)]
    public void EllipsisUsesActualShapedWidthAndChangesRenderedPixels(TextHorizontalAlignment alignment)
    {
        using SKTypeface typeface = SKTypeface.FromFamilyName("Arial");
        // HarfBuzz 2.88生产入口仍接收SKPaint，度量门禁必须使用相同接口；只在此处兼容旧属性。
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = typeface, TextSize = 20 };
#pragma warning restore CS0618
        using SKShaper shaper = new(typeface);
        // 预期为三个H和完整省略号，额外1点容差不够放入第四个H。
        float width = shaper.Shape("HHH…", paint).Width + 1;
        SKColor[] expected = Render("HHH…", TextTrimming.None);
        Assert.Contains(expected, pixel => pixel.Red < 128);
        Assert.Equal(expected, Render("HHHHHHHHHH", TextTrimming.EllipsisCharacter));
        Assert.False(expected.SequenceEqual(Render("HHHHHHHHHH", TextTrimming.None)));

        SKColor[] Render(string text, TextTrimming mode)
        {
            using SKBitmap bitmap = new(300, 200);
            using SKCanvas canvas = new(bitmap);
            canvas.Clear(SKColors.White);
            SkiaPdfWriter.DrawComponent(canvas, new LayoutComponent
            {
                Bounds = new(5, 5, width * 25.4 / 72, 30), FontFamily = "Arial", FontSize = 20,
                Foreground = "#000000", Content = new TextLayoutContent
                { Text = text, WordWrap = false, Trimming = mode, HorizontalAlignment = alignment }
            }, SKPoint.Empty);
            canvas.Flush();
            return bitmap.Pixels;
        }
    }
}
