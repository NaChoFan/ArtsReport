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
        var lines = cell.MeasuredLines ?? MeasuredTextLineBreaker.BreakLines(cell.Text, width,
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
        double advance = MeasuredTextLineBreaker.SplitLines(cell.Text).Max(line => ReportTextMeasurement.MeasureWidth(line, style, options));
        if (advance > 0 && component.Content is TableLayoutContent { MeasureFittedCells: true })
            advance = LegacyTextMetrics.MeasureAutoWidth(advance, style);
        double result = advance + HorizontalPadding(cell, component);
        foreach (var child in cell.Components)
            if (child.IsVisible) result = Math.Max(result, child.Bounds.Right);
        if (!double.IsFinite(result) || result < 0) throw new ReportLayoutException("表格单元格测量宽度必须为非负有限毫米值。");
        return result;
    }

    /// <summary>按合并后的总宽度扣除留白、折行，再累加字体包络；无真实测量器时沿用既有估算策略。</summary>
    internal static double RequiredHeight(TableLayoutCell cell, double width, LayoutComponent component, ReportLayoutOptions options)
    {
        var style = TableCellStyleResolver.Resolve(component, cell);
        double available = Math.Max(.1, width - HorizontalPadding(cell, component));
        double vertical = cell.Padding is { } padding ? padding.Top + padding.Bottom : 1;
        // 适应页宽的动态列会使原来的一行拆成多行，必须先按缩窄后的实际宽度重排，再参与分页。
        if (component.Content is TableLayoutContent { MeasureFittedCells: true } table && cell.Text.Length > 0)
        {
            var content = (TextLayoutContent)style.Content!;
            content.UseLegacyFontMetrics = true;
            style.Bounds = style.Bounds with { Width = cell.Padding is null ? available : width };
            double overhang = LegacyTextMetrics.PrepareLines(style, content, options);
            // 原生表格默认上下各一设计像素，整块文字只计算一次外伸留量，换行不得逐行重复追加。
            if (cell.Padding is null) vertical = LayoutUnitConverter.PixelsToMillimeters(2);
            vertical += overhang;
            if (table.MatrixColumnSizes.Count > 0)
            {
                // 浏览器字体包络取整到像素。仅当原型与当前单行在半像素舍入误差内时恢复其小数行距。
                double interval = table.NativeSingleLineHeight - vertical;
                if (interval > 0 && Math.Abs(interval - content.FixedLineHeight) <= LayoutUnitConverter.PixelsToMillimeters(.5))
                    content.FixedLineHeight = interval;
            }
            cell.MeasuredLines = table.ColumnsShrunkToPage && cell.WordWrap && content.MeasuredLines is { Count: > 1 } measured
                ? JoinWrappedSpaces(cell.Text, measured) : content.MeasuredLines;
            cell.MeasuredLineHeight = content.FixedLineHeight;
        }
        var lines = cell.MeasuredLines ?? MeasuredTextLineBreaker.BreakLines(cell.Text, available,
            text => ReportTextMeasurement.MeasureWidth(text, style, options), cell.WordWrap);
        double height = cell.MeasuredLines is not null ? lines.Count * cell.MeasuredLineHeight
            : options.TextMeasurer is IReportTextFontMetricsProvider
            ? lines.Sum(line => ReportTextMeasurement.MeasureLineHeight(line, style, options))
            : lines.Count * ReportTextMeasurement.MeasureLineHeight(style, options);
        double result = height + vertical;
        foreach (var child in cell.Components)
            if (child.IsVisible) result = Math.Max(result, child.Bounds.Bottom);
        if (!double.IsFinite(result) || result < 0) throw new ReportLayoutException("表格单元格测量高度必须为非负有限毫米值。");
        return result;
    }

    /// <summary>缩窄列后，刚好落在软折行边界上的普通词间空格属于上一行。保留原字符和显式空白行。</summary>
    internal static IReadOnlyList<string> JoinWrappedSpaces(string text, IReadOnlyList<string> lines)
    {
        static bool OnlySpaces(string value) => value.Length > 0 && value.All(c => c == ' ');
        if (!lines.Skip(1).Any(OnlySpaces)) return lines;
        var soft = MeasuredTextLineBreaker.GetSoftLineBreaks(text, lines);
        List<string> result = new(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            int trailing = 0;
            while (soft[i] && OnlySpaces(lines[i + 1])) trailing += lines[++i].Length;
            result.Add(trailing == 0 ? line : line + new string(' ', trailing));
        }
        return result;
    }

    /// <summary>原生自动矩阵和字段表默认左右各两设计像素，普通表格继续沿用一毫米总留白。</summary>
    private static double HorizontalPadding(TableLayoutCell cell, LayoutComponent component)
        => cell.Padding is { } padding ? padding.Left + padding.Right
            : component.Content is TableLayoutContent { MeasureFittedCells: true }
                ? LayoutUnitConverter.PixelsToMillimeters(4) : 1;
}
