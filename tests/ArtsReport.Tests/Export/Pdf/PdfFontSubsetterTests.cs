using System.Text;
using ArtsReport.Export.Pdf;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using Xunit.Abstractions;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>在现有本机HarfBuzz上验证保留字形编号、整形与度量的字体子集，不调用打印或安装字体。</summary>
public sealed class PdfFontSubsetterTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>将原始/子集字节数写入真实测试记录，不把字体文件复制到仓库。</summary>
    public PdfFontSubsetterTests(ITestOutputHelper output) { _output = output; }

    /// <summary>中文常规/粗体及复杂连写字形均由原字体解析，子集重新打开后编号/位置/宽度保持。</summary>
    [Theory]
    [InlineData("Microsoft YaHei", false, "挂号凭证 0007 金额12.50")]
    [InlineData("Microsoft YaHei", true, "挂号凭证 0007 金额12.50")]
    [InlineData("Arial", false, "office fi ffi السلام عليكم A\u0301")]
    [InlineData("Microsoft YaHei", false, "RTF office AV To")]
    public void SubsetPreservesShapedGlyphsAndMetrics(string family, bool bold, string text)
    {
        using SKTypeface face = SKTypeface.FromFamilyName(family, bold ? SKFontStyle.Bold : SKFontStyle.Normal);
        // 生产共享整形器仍以SkiaSharp.HarfBuzz 2.88的SKPaint重载工作；测试依赖图较新Skia仅在此对照旧路径。
#pragma warning disable CS0618
        using SKPaint paint = new() { Typeface = face, TextSize = 13, SubpixelText = true, IsAntialias = true };
        using SKShaper originalShaper = new(face);
        _output.WriteLine($"字体表诊断：kern={face.GetTableTags().Contains(0x6b65726eu)}, fvar={face.GetTableTags().Contains(0x66766172u)}, GPOS={face.GetTableTags().Contains(0x47504f53u)}。");
        SKShaper.Result original = originalShaper.Shape(text, paint);
        PdfFontSubsetResult result = PdfFontSubsetter.Create(face, text.EnumerateRunes().Select(rune => (uint)rune.Value).Distinct().ToArray(), original.Codepoints.Select(glyph => checked((ushort)glyph)).Distinct().ToArray());
        // 非Windows环境缺少系统字体/子集ABI时只能退回原字体，不冒称已测CJK实际安装环境。
        if (!OperatingSystem.IsWindows() && result.Content is null) { Assert.NotEqual("Created", result.Reason); return; }
        Assert.Equal("Created", result.Reason); Assert.NotNull(result.Content);
        using SKData data = SKData.CreateCopy(result.Content);
        using SKTypeface subset = SKTypeface.FromData(data);
        using SKShaper subsetShaper = new(subset);
        using SKPaint subsetPaint = new() { Typeface = subset, TextSize = paint.TextSize, SubpixelText = true, IsAntialias = true };
        SKShaper.Result actual = subsetShaper.Shape(text, subsetPaint);
        Assert.Equal(original.Codepoints, actual.Codepoints);
        Assert.Equal(original.Clusters, actual.Clusters);
        Assert.Equal(original.Points, actual.Points);
        Assert.Equal(original.Width, actual.Width, 5);
        Assert.Equal(paint.FontMetrics.Ascent, subsetPaint.FontMetrics.Ascent, 5);
        Assert.Equal(paint.FontMetrics.Descent, subsetPaint.FontMetrics.Descent, 5);
#pragma warning restore CS0618
        using SKStreamAsset source = face.OpenStream();
        _output.WriteLine($"字体子集准备/{family}/{bold}：原始字体流{source.Length}字节→子集{result.Content.Length}字节；字形/簇/位置/宽度/升降部一致，不是PDF最终大小。");
        Assert.True(result.Content.Length < source.Length, "子集应小于原字体，不能以原字体原样返回冒充优化。");
        if (OperatingSystem.IsWindows() && family == "Microsoft YaHei")
        {
            Assert.True(result.Content.Length < 1024 * 1024, "短票样CJK字体子集应小于1MiB原始字节。");
            using SKFont originalFont = new(face); using SKFont subsetFont = new(subset);
            Assert.True(originalFont.ContainsGlyph('钟')); Assert.False(subsetFont.ContainsGlyph('钟'));
        }
    }

    /// <summary>禁止子集的OS/2标志不能被原生优化绕过。</summary>
    [Theory]
    [InlineData(0x0000, true)] [InlineData(0x0004, true)] [InlineData(0x0100, false)] [InlineData(0x0104, false)]
    [InlineData(0x0002, false)] [InlineData(0x0200, false)]
    public void FontNoSubsettingFlagIsRespected(int flags, bool allowed)
    {
        byte[] os2 = new byte[10]; os2[8] = (byte)(flags >> 8); os2[9] = (byte)flags;
        Assert.Equal(allowed, PdfFontSubsetter.AllowsSubsetting(os2));
    }

    /// <summary>许可表缺失或截断时不自行推断允许改写字体。</summary>
    [Fact]
    public void MissingPermissionTableCannotAuthorizeSubsetting()
    { Assert.False(PdfFontSubsetter.AllowsSubsetting(null)); Assert.False(PdfFontSubsetter.AllowsSubsetting(new byte[9])); }

    /// <summary>彩色字形度量相同也不能证明调色板/图片保真，本阶段明确保留原字体。</summary>
    [Fact]
    public void ColorFontKeepsOriginalProgram()
    {
        using SKTypeface face = SKTypeface.FromFamilyName("Segoe UI Emoji");
        if (!face.GetTableTags().Any(tag => tag is 0x434f4c52u or 0x43424454u or 0x73626978u or 0x53564720u)) return;
        var result = PdfFontSubsetter.Create(face, [0x1f600u], []);
        Assert.Null(result.Content); Assert.Equal("UnsupportedOutlineOrLayout", result.Reason);
    }

    /// <summary>非法Unicode在调用本机代码前拒绝，不让代理码点或超范围值进入集合。</summary>
    [Theory]
    [InlineData(0xd800u)] [InlineData(0x110000u)]
    public void InvalidScalarIsRejected(uint scalar)
    {
        using SKTypeface face = SKTypeface.FromFamilyName("Arial");
        Assert.Throws<ArgumentException>(() => PdfFontSubsetter.Create(face, [scalar], []));
    }
}
