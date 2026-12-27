namespace ArtsReport.Layout;

/// <summary>普通表格与Matrix共用单格尺寸度量；消费最终样式和已求值文本，不重新执行表达式。</summary>
internal static class TableCellTextMeasurement
{
    /// <summary>按相同字体度量取出片段可容纳的完整视觉行；仅分段时规范换行，不拆Unicode文本元素。</summary>
    internal static (string Head, string Tail) SplitText(TableLayoutCell cell, LayoutComponent component,
        ReportLayoutOptions options, (double Width, double Height) bounds)
    {
        var style = TableCellStyleResolver.Resolve(component, cell);
        double width = Math.Max(.1, bounds.Width - (cell.Padding is { } padding ? padding.Left + padding.Right : 1));
        double available = Math.Max(0, bounds.Height - (cell.Padding is { } vertical ? vertical.Top + vertical.Bottom : 1));
        var lines = MeasuredTextLineBreaker.BreakLines(cell.Text, width,
            text => ReportTextMeasurement.MeasureWidth(text, style, options), cell.WordWrap);
        int count = 0; double used = 0;
        foreach (string line in lines)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            double height = ReportTextMeasurement.MeasureLineHeight(line, style, options);
            if (used + height > available + .000001) break;
            used += height; count++;
        }
        if (count == lines.Count) return (cell.Text, string.Empty);
        if (count == 0) return (string.Empty, cell.Text);
        return (string.Join("\n", lines.Take(count)), string.Join("\n", lines.Skip(count)));
    }

    /// <summary>最长显式行的整串宽度加水平留白；供Table和Matrix共用，不重复求值或依赖旧框宽。</summary>
    internal static double RequiredWidth(TableLayoutCell cell, LayoutComponent component, ReportLayoutOptions options)
    {
        var style = TableCellStyleResolver.Resolve(component, cell);
        double result = MeasuredTextLineBreaker.SplitLines(cell.Text).Max(line => ReportTextMeasurement.MeasureWidth(line, style, options))
            + (cell.Padding is { } padding ? padding.Left + padding.Right : 1);
        foreach (var child in cell.Components)
            if (child.IsVisible) result = Math.Max(result, child.Bounds.Right);
        if (!double.IsFinite(result) || result < 0) throw new ReportLayoutException("表格单元格测量宽度必须为非负有限毫米值。");
        return result;
    }

    /// <summary>按合并后的总宽度扣除留白、折行，再累加字体包络；无真实测量器时沿用既有估算策略。</summary>
    internal static double RequiredHeight(TableLayoutCell cell, double width, LayoutComponent component, ReportLayoutOptions options)
    {
        var style = TableCellStyleResolver.Resolve(component, cell);
        double available = Math.Max(.1, width - (cell.Padding is { } padding ? padding.Left + padding.Right : 1));
        var lines = MeasuredTextLineBreaker.BreakLines(cell.Text, available,
            text => ReportTextMeasurement.MeasureWidth(text, style, options), cell.WordWrap);
        double height = options.TextMeasurer is IReportTextFontMetricsProvider
            ? lines.Sum(line => ReportTextMeasurement.MeasureLineHeight(line, style, options))
            : lines.Count * ReportTextMeasurement.MeasureLineHeight(style, options);
        double result = height + (cell.Padding is { } vertical ? vertical.Top + vertical.Bottom : 1);
        foreach (var child in cell.Components)
            if (child.IsVisible) result = Math.Max(result, child.Bounds.Bottom);
        if (!double.IsFinite(result) || result < 0) throw new ReportLayoutException("表格单元格测量高度必须为非负有限毫米值。");
        return result;
    }
}
