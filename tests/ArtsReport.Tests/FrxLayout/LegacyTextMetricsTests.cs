using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>以无脚本的普通文字核对旧宿主字体策略，覆盖换行、自动尺寸及真实字形回退。</summary>
public sealed class LegacyTextMetricsTests
{
    /// <summary>窄框把尾部数字作为整体换行；加宽一个设计像素或禁止换行时仍输出一行。</summary>
    /// <param name="width">含左右各两像素留白的外框宽度，单位为像素。</param>
    /// <param name="wrap">是否需要按字形测量折行。</param>
    /// <param name="lineCount">预期的视觉行数。</param>
    /// <returns>完成布局与模型不变性核对的任务。</returns>
    [Theory]
    [InlineData(56.7, true, 2)]
    [InlineData(57.7, true, 1)]
    [InlineData(56.7, false, 1)]
    public async Task WidthAllowanceKeepsNumericSuffixTogether(double width, bool wrap, int lineCount)
    {
        double inset = LayoutUnitConverter.PixelsToMillimeters(2);
        TextObject text = new()
        {
            Text = "甲乙丙01", FontSize = 9, WordWrap = wrap, Width = LayoutUnitConverter.PixelsToMillimeters(width),
            Height = 10, Padding = new() { Left = inset, Right = inset }, HorizontalAlignment = TextHorizontalAlignment.Center,
        };
        var item = await PrepareAsync(text, new LegacyMetricProbe());
        var content = Assert.IsType<TextLayoutContent>(item.Content);
        Assert.Equal(lineCount, content.MeasuredLines!.Count);
        Assert.Equal(lineCount == 2 ? "甲乙丙|01" : text.Text, string.Join("|", content.MeasuredLines!));
        Assert.Equal(text.Text, content.Text);
        Assert.Equal(text.Width, item.Bounds.Width);
        Assert.Equal(text.FontSize, item.FontSize);
        Assert.Equal(0, text.FixedLineHeight);
        content.Text = string.Empty;
        Assert.Null(content.MeasuredLines);
    }

    /// <summary>全角字及全角标点的整行余量允许极小舍入误差，真实窄列和半角混排仍保留原折行。</summary>
    /// <param name="sample">参与旧宿主排版的合成正文。</param>
    /// <param name="width">含左右内边距的外框毫米宽度。</param>
    /// <param name="expected">用竖线标记每个预期折行点的正文。</param>
    /// <returns>核对折行、自动增长高度与原始文本的任务。</returns>
    [Theory]
    [InlineData("（春夏秋冬天地日月星，风雨雷电东南西北）", 25, "（春夏秋冬天地|日月星，风雨雷|电东南西北）")]
    [InlineData("甲乙丙丁戊己庚", 24.99, "甲乙丙丁戊己|庚")]
    [InlineData("ABCDEFGHIJKLMN", 25, "ABCDEFGHIJKLM|N")]
    [InlineData("甲乙丙丁戊己AB", 25, "甲乙丙丁戊己|AB")]
    public async Task FullWidthAllowanceAbsorbsOnlyRoundingAtTheLineBoundary(string sample, double width, string expected)
    {
        double inset = LayoutUnitConverter.PixelsToMillimeters(2);
        TextObject text = new()
        {
            Text = sample, FontSize = 9, Width = width, Height = 5, CanGrow = true, WordWrap = true,
            Padding = new() { Left = inset, Right = inset },
        };
        var item = await PrepareAsync(text, new LegacyMetricProbe());
        var content = Assert.IsType<TextLayoutContent>(item.Content);
        Assert.Equal(expected, string.Join("|", content.MeasuredLines!));
        Assert.Equal(sample, content.Text);
        Assert.Equal(width, item.Bounds.Width);
        double em = LayoutUnitConverter.PixelsToMillimeters(12);
        double allowance = em / 8 + LayoutUnitConverter.PixelsToMillimeters(1);
        if (char.IsAscii(sample[^1])) allowance -= em * 36 / 256;
        Assert.Equal(expected.Split('|').Length * content.FixedLineHeight + allowance, item.Bounds.Height, 5);
    }

    /// <summary>普通 SDK 的正文即便只多出百分之一毫米以内，也要按真实字形宽度换行。</summary>
    /// <returns>核对未使用兼容行快照且文本高度恰为两行的任务。</returns>
    [Fact]
    public async Task NativeTextStillWrapsWhenTheGlyphsExceedTheColumn()
    {
        TextObject text = new()
        {
            Text = "春夏秋冬", FontSize = 12, Width = 4 * 12 * 25.4 / 72 - 0.005, Height = 5,
            CanGrow = true, WordWrap = true,
        };
        var item = await PrepareAsync(text, new LegacyMetricProbe(), false);
        Assert.Null(Assert.IsType<TextLayoutContent>(item.Content).MeasuredLines);
        Assert.Equal(2 * 12 * 1.2, LayoutUnitConverter.MillimetersToPoints(item.Bounds.Height), 5);
    }

    /// <summary>每个文字块只加一次测量余量，显式行高和普通 SDK 不使用这套推断。</summary>
    /// <returns>核对两行文本的累计高度和固定行高优先级的任务。</returns>
    [Fact]
    public async Task PrimaryFontAdvanceAndOncePerBlockAllowance()
    {
        TextObject text = new() { Text = "测试第一行\r\n  第二行", FontSize = 10, Width = 60, Height = 25, CanShrink = true };
        var item = await PrepareAsync(text, new LegacyMetricProbe());
        var content = Assert.IsType<TextLayoutContent>(item.Content);
        Assert.Equal(11.40625, LayoutUnitConverter.MillimetersToPoints(content.FixedLineHeight), 5);
        Assert.Equal(24.8125, LayoutUnitConverter.MillimetersToPoints(item.Bounds.Height), 5);
        var normal = await PrepareAsync(text, new LegacyMetricProbe(), false);
        Assert.Null(Assert.IsType<TextLayoutContent>(normal.Content).MeasuredLines);
        Assert.Equal(24, LayoutUnitConverter.MillimetersToPoints(normal.Bounds.Height), 5);
        text.FixedLineHeight = 5;
        Assert.Equal(10, (await PrepareAsync(text, new LegacyMetricProbe())).Bounds.Height, 5);
    }

    /// <summary>段末空格超出行宽时保留原文但不单独占行。手工空行、下段及末句标点仍按原顺序输出。</summary>
    /// <returns>测量完整段落并确认实际行数的任务。</returns>
    [Fact]
    public async Task OverflowingTrailingSpacesDoNotPushTheFollowingParagraphDown()
    {
        var text = new TextObject
        {
            Text = "甲乙丙丁  \r\n\r\n末段，完。", FontSize = 10, Width = 16.1, Height = 24, WordWrap = true,
        };
        var item = await PrepareAsync(text, new LegacyMetricProbe());
        var content = Assert.IsType<TextLayoutContent>(item.Content);
        Assert.Equal("甲乙丙丁  ||末段，|完。", string.Join("|", content.MeasuredLines!));
        Assert.Equal(text.Text, content.Text);
    }

    /// <summary>行首标点与前一完整文字元素一起移到下一行；极窄框不向前回退，非兼容模式仍按原宽度拆分。</summary>
    /// <param name="sample">参与换行的原文。</param>
    /// <param name="width">以编码单元进行模拟量度的可用宽度。</param>
    /// <param name="expected">用竖线表示各自动换行点的兼容结果。</param>
    [Theory]
    [InlineData("项目名称:", 4, "项目名|称:")]
    [InlineData("甲乙丙，丁", 3, "甲乙|丙，丁")]
    [InlineData("甲乙。", 1, "甲|乙|。")]
    [InlineData("甲乙a\u0301！", 4, "甲乙|a\u0301！")]
    [InlineData("甲乙   ", 2, "甲乙   ")]
    public void ClosingMarksWrapWithThePreviousTextElement(string sample, int width, string expected)
    {
        var ranges = MeasuredTextLineBreaker.WrapLineRanges(sample, width, (_, length) => length, true);
        Assert.Equal(expected, string.Join("|", ranges.Select(range => sample[range])));
        var ordinary = MeasuredTextLineBreaker.WrapLineRanges(sample, width, (_, length) => length);
        Assert.Equal(sample, string.Concat(ordinary.Select(range => sample[range])));
        Assert.Equal(width, sample[ordinary[0]].Length);
    }

    /// <summary>长单词仍可拆行，组合字符保持完整，所有区间拼接能恢复原文。</summary>
    [Fact]
    public void LongWordAndGraphemeAreNotLostAtAWordBoundary()
    {
        const string source = "甲乙12a\u0301bcdef丙";
        var lines = MeasuredTextLineBreaker.WrapLineRanges(source, 3, (_, length) => length, true)
            .Select(range => source[range]).ToArray();
        Assert.Equal("甲乙", lines[0]);
        Assert.Contains(lines, line => line.Contains("a\u0301", StringComparison.Ordinal));
        Assert.Equal(source, string.Concat(lines));
    }

    /// <summary>主字体与宋体都存在时，只放大主字体缺失的中文段，常规数字仍由主字体绘制。</summary>
    /// <returns>核对真实整形宽度与运行时自动宽度的任务。</returns>
    [Fact]
    public async Task LinkedChineseGlyphsKeepPrimaryPointSize()
    {
        using var latin = SKFontManager.Default.MatchFamily("Microsoft Sans Serif");
        using var chinese = SKFontManager.Default.MatchFamily("SimSun");
        if (latin?.FamilyName != "Microsoft Sans Serif" || chinese?.FamilyName is not ("SimSun" or "宋体")) return;
        using SKFont font = new(latin, 12);
        if (font.ContainsGlyph('甲')) return;
        var text = new TextObject
        {
            Text = "甲乙丙丁戊己", FontFamily = latin.FamilyName, FontSize = 12, Width = 30, Height = 7,
            AutoWidth = true, WordWrap = false, Padding = new() { Left = 2 * 25.4 / 96, Right = 2 * 25.4 / 96 },
        };
        var prepared = await PrepareAsync(text, new SkiaReportTextMeasurer());
        Assert.Equal(12, prepared.FontSize);
        Assert.InRange(LayoutUnitConverter.MillimetersToPoints(prepared.Bounds.Width), 89.28, 89.36);
        Assert.InRange(SkiaShapedTextLine.MeasureWidth(text.Text, prepared, 12), 79.19f, 79.21f);
        var normal = await PrepareAsync(text, new SkiaReportTextMeasurer(), false);
        Assert.Equal(SkiaShapedTextLine.MeasureWidth("123", normal, 12), SkiaShapedTextLine.MeasureWidth("123", prepared, 12));
    }

    /// <summary>在具备对应系统字体时，只有缺少实际粗体轮廓的字体才允许补描边。</summary>
    /// <param name="family">测试所需的系统字体名称。</param>
    /// <param name="stroke">是否应改用常规字形加描边。</param>
    [Theory]
    [InlineData("SimSun", true)]
    [InlineData("Arial", false)]
    public void DistinguishSyntheticAndRealBoldFaces(string family, bool stroke)
    {
        var face = SKFontManager.Default.MatchFamily(family, SKFontStyle.Bold);
        if (face is null) return;
        try
        {
            if (face.FamilyName != family) return;
            Assert.Equal(stroke, SkiaLegacyFont.UseStrokeForBold(ref face, SKFontStyle.Bold));
            using var resolved = face.FontStyle;
            Assert.Equal(!stroke, resolved.Weight >= 600);
        }
        finally { face.Dispose(); }
    }

    /// <summary>只准备一个普通文本，不依赖数据源、磁盘模板、脚本或桌面宿主。</summary>
    /// <param name="text">要放入页眉的合成文本。</param>
    /// <param name="probe">固定数据或本机字体测量器。</param>
    /// <param name="legacy">是否启用旧宿主兼容策略。</param>
    /// <returns>本次布局的唯一文字组件。</returns>
    private static async Task<LayoutComponent> PrepareAsync(TextObject text, IReportTextMeasurer probe, bool legacy = true)
    {
        var report = ReportDocumentFactory.CreateBlank();
        report.Pages[0].Bands[0].Components.Add(text);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { UseLegacyTextLayout = legacy, TextMeasurer = probe });
        return Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components));
    }
}
