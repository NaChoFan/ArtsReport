namespace ArtsReport.Layout;

/// <summary>RTF逻辑分行、Unicode范围折行及样式切片的唯一平台无关入口。</summary>
public static class RichTextVisualLineBuilder
{
    /// <summary>解析已求值RTF，通过宿主度量形成独立视觉行，不执行表达式或修改源内容。</summary>
    /// <param name="content">已求值RTF内容；图片位置策略沿用现有解析器。</param>
    /// <param name="maximumWidth">与回调相同单位的可用宽度，正无穷或零表示不额外拆分。</param>
    /// <param name="measure">度量一组有序样式段，须覆盖空行的继承字体指标。</param>
    /// <returns>保留空行和原段落序号的独立结果，不含本机资源。</returns>
    public static IReadOnlyList<RichTextVisualLine> Build(RichTextLayoutContent content, double maximumWidth, Func<IReadOnlyList<RichTextLayoutRun>, RichTextLineMetrics> measure)
    {
        ArgumentNullException.ThrowIfNull(content); ArgumentNullException.ThrowIfNull(measure);
        if (double.IsNaN(maximumWidth) || maximumWidth < 0) throw new ReportLayoutException("富文本可用宽度不能为负数或NaN。");
        List<List<RichTextLayoutRun>> logical = [[]];
        foreach (var run in RichTextPlainTextConverter.ParseRtfRuns(content.Content, content.PicturesInParagraph))
        {
            var parts = MeasuredTextLineBreaker.SplitLines(run.Text);
            for (int index = 0; index < parts.Length; index++)
            {
                // 换行末尾的空片段只是空行继承上下文；下一段有正文时用其实际字体，不能带入上一行高度。
                // 真正全空的段落仍保留全部空Run，维持段落终止位置的字号/样式。
                if (parts[index].Length > 0 && logical[^1].Count > 0 && logical[^1][^1].Text.Length == 0)
                    logical[^1].RemoveAll(part => part.Text.Length == 0);
                logical[^1].Add(run.WithText(parts[index]));
                if (index + 1 < parts.Length) logical.Add([]);
            }
        }
        List<RichTextVisualLine> result = [];
        for (int index = 0; index < logical.Count; index++) result.AddRange(Wrap(logical[index], maximumWidth, measure, index));
        return result;
    }

    /// <summary>范围缓存仅限本次逻辑行，避免重复整形最终行；不能跨字体加载周期保存。</summary>
    private static IReadOnlyList<RichTextVisualLine> Wrap(IReadOnlyList<RichTextLayoutRun> runs, double width, Func<IReadOnlyList<RichTextLayoutRun>, RichTextLineMetrics> measure, int paragraph)
    {
        string text = string.Concat(runs.Select(run => run.Text));
        Dictionary<(int, int), RichTextLineMetrics> metrics = [];
        IReadOnlyList<RichTextLayoutRun> Slice(int start, int length) => start == 0 && length == text.Length ? runs : SliceRuns(runs, start, length);
        RichTextLineMetrics Measure(int start, int length)
        {
            if (metrics.TryGetValue((start, length), out var cached)) return cached;
            var value = measure(Slice(start, length));
            if (value is null || !double.IsFinite(value.Width) || value.Width < 0 || !double.IsFinite(value.Height) || value.Height <= 0)
                throw new ReportLayoutException("富文本候选行度量必须包含非负有限宽度和正有限高度。");
            metrics.Add((start, length), value); return value;
        }
        var ranges = MeasuredTextLineBreaker.WrapLineRanges(text, width, (start, length) => Measure(start, length).Width,
            keepWords: runs.Any(run => run.ParagraphAlignment is not null));
        return ranges.Select(range =>
        {
            var (start, length) = range.GetOffsetAndLength(text.Length); var size = Measure(start, length);
            return new RichTextVisualLine { ParagraphIndex = paragraph, Width = size.Width, Height = size.Height,
                Runs = Slice(start, length).Select(run => run.WithText(run.Text)).ToArray() };
        }).ToArray();
    }

    /// <summary>只按原始UTF-16位置取交集，不使用相同显示文字反查字体或颜色。</summary>
    private static IReadOnlyList<RichTextLayoutRun> SliceRuns(IReadOnlyList<RichTextLayoutRun> runs, int start, int length)
    {
        List<RichTextLayoutRun> slice = []; int offset = 0, end = start + length;
        foreach (var run in runs)
        {
            int runEnd = offset + run.Text.Length; int left = Math.Max(start, offset), right = Math.Min(end, runEnd);
            if (right > left) slice.Add(run.WithText(run.Text.Substring(left - offset, right - left)));
            offset = runEnd; if (offset >= end) break;
        }
        return slice;
    }
}
