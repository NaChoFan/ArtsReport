namespace ArtsReport.Layout;

/// <summary>自动尺寸共用的整串测量入口；未注入真实字体策略时保留旧平台无关估算。</summary>
internal static class ReportTextMeasurement
{
    /// <summary>真实垂直能力存在时使用实际指标，否则保留字号1.2倍估算；非法指标不静默回退。</summary>
    internal static double MeasureLineHeight(LayoutComponent style, ReportLayoutOptions options)
        => MeasureLineHeight(style, options, out _);

    /// <summary>一次读取主字体行高及外部行距，供旧宿主计算末行留量，仍执行同一组有效性检查。</summary>
    /// <param name="style">最终字体和字号。</param>
    /// <param name="options">本次准备使用的测量策略。</param>
    /// <param name="leading">主字体额外行距，单位为毫米，估算时为零。</param>
    /// <returns>含外部行距的毫米行高。</returns>
    internal static double MeasureLineHeight(LayoutComponent style, ReportLayoutOptions options, out double leading)
    {
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        leading = 0;
        if (options.TextMeasurer is not IReportFontMetricsProvider provider)
            return Math.Max(1, style.FontSize ?? 10) * 25.4 / 72 * 1.2;
        var metrics = provider.MeasureFontMetrics(style);
        double height = ValidateLineHeight(metrics, options);
        leading = metrics.Leading;
        return height;
    }

    /// <summary>优先使用实际本行文字的回退包络；旧测量策略仍委托原入口，不改变接口契约。</summary>
    internal static double MeasureLineHeight(string text, LayoutComponent style, ReportLayoutOptions options)
    {
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        if (options.TextMeasurer is not IReportTextFontMetricsProvider provider) return MeasureLineHeight(style, options);
        return ValidateLineHeight(provider.MeasureFontMetrics(text, style), options);
    }

    /// <summary>两种垂直能力共享数值与取消校验，不允许错误回退字体指标静默转成主字体估算。</summary>
    private static double ValidateLineHeight(ReportFontMetrics? metrics, ReportLayoutOptions options)
    {
        if (metrics is null || new[] { metrics.Ascent, metrics.Descent, metrics.Leading }.Any(value => !double.IsFinite(value) || value < 0))
            throw new ReportLayoutException("字体垂直指标必须为非负有限毫米距离。");
        double height = metrics.Ascent + metrics.Descent + metrics.Leading;
        if (!double.IsFinite(height) || height <= 0) throw new ReportLayoutException("字体推荐行高必须为正有限毫米值。");
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        return height;
    }

    /// <summary>逐次检查取消及测量结果，禁止NaN/负数进入分页几何。</summary>
    internal static double MeasureWidth(string text, LayoutComponent style, ReportLayoutOptions options)
    {
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        double width = options.TextMeasurer?.MeasureWidth(text, style)
            ?? TextLayoutLineBreaker.MeasureLongestLine(text, style.FontSize ?? 10);
        if (!double.IsFinite(width) || width < 0) throw new ReportLayoutException("字体测量宽度必须是非负有限毫米数值。");
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        return width;
    }
}
