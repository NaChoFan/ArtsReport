using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>将旧宿主普通文字的测量留量与实际字形前进量分开。所有计算使用毫米，不改变绘制字号和裁剪框。</summary>
internal static class LegacyTextMetrics
{
    // 旧宿主的整串测量包含约 3% 的字距留量和左右各 1/6 em 的外伸空间，仅参与选行和自适应宽度。
    private const double AdvanceFactor = 1.03;

    // 旧宿主实测全角整行能容纳时，估算留量可能多出约 0.008 毫米。容差上限取百分之一毫米，
    // 不足 300 DPI 的八分之一像素，仅抵消整行一次留量误差，不按字符累加。
    private const double FullWidthToleranceMillimeters = 0.01;

    /// <summary>用最终字体计算自动宽度，额外一个设计像素只加在整块文字末尾。</summary>
    /// <param name="advance">最长行整形后的前进量，单位为毫米。</param>
    /// <param name="style">应用命名样式和条件格式后的组件。</param>
    /// <returns>不含模板四边留白的文字宽度，单位为毫米。</returns>
    internal static double MeasureAutoWidth(double advance, LayoutComponent style)
        => advance * AdvanceFactor + Em(style) / 3 + LayoutUnitConverter.PixelsToMillimeters(1);

    /// <summary>准备旧宿主的视觉行和默认基线间距。保留正文、显式行高及自动换行开关。</summary>
    /// <param name="style">已计算自动宽度和最终字号的普通文本。</param>
    /// <param name="content">仅写入运行时行快照和未指定行高时的毫米行距。</param>
    /// <param name="options">本次准备的真实字体测量策略及取消状态。</param>
    /// <returns>默认行高下整块文字应额外保留的高度，单位为毫米。</returns>
    internal static double PrepareLines(LayoutComponent style, TextLayoutContent content, ReportLayoutOptions options)
    {
        if (!content.UseLegacyFontMetrics || content.Text.Length == 0) return 0;
        double em = Em(style);
        double width = content.Padding is { } padding
            ? ReportPaddingGeometry.ContentBounds(style.Bounds, padding, 1).Width : style.Bounds.Width;
        // 先反算可容纳的真实前进量。极窄但非零的框仍按单个完整文字元素回退。
        double available = width <= 0 ? 0 : Math.Max(double.Epsilon, (width - em / 3) / AdvanceFactor);
        string[] paragraphs = MeasuredTextLineBreaker.SplitLines(content.Text);
        content.MeasuredLines = !content.WordWrap ? paragraphs : paragraphs.SelectMany(line =>
            MeasuredTextLineBreaker.WrapLineRanges(line, available,
                (start, length) => MeasureCandidate(line.Substring(start, length)),
                keepWords: true).Select(range => line[range])).ToArray();

        if (content.FixedLineHeight > 0 || content.LineHeight > 0) return 0;
        // 行距由主字体决定，回退段只改变本行的字形和基线。ASCII 尾行不重复计算末尾的外部行距。
        content.FixedLineHeight = ReportTextMeasurement.MeasureLineHeight(style, options, out double leading);
        double tail = content.MeasuredLines[^1].All(char.IsAscii) ? leading : 0;
        return em / 8 + LayoutUnitConverter.PixelsToMillimeters(1) - tail;

        // 仅在字形本身能完整绘制、整串实测为每字一 em 时吸收舍入误差。
        // 半角、混排和确实过窄的列仍使用原始测量结果，避免吞掉需要换行的数字或单位。
        double MeasureCandidate(string candidate)
        {
            double advance = ReportTextMeasurement.MeasureWidth(candidate, style, options);
            if (advance <= available || advance > width
                || (advance - available) * AdvanceFactor > FullWidthToleranceMillimeters) return advance;
            return Math.Abs(advance - candidate.Length * em) <= FullWidthToleranceMillimeters && !candidate.Any(char.IsAscii)
                ? available : advance;
        }
    }

    /// <summary>把最终磅值换算为供留量计算使用的毫米字号，沿用真实测量器的最小字号。</summary>
    /// <param name="style">待测量的运行时文字。</param>
    /// <returns>一个 em 对应的毫米数。</returns>
    private static double Em(LayoutComponent style)
        => LayoutUnitConverter.PixelsToMillimeters(ReportUnitConverter.PointsToPixels(Math.Max(1, style.FontSize ?? 10)));
}
