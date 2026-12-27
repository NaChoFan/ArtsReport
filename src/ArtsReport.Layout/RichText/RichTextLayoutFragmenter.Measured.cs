namespace ArtsReport.Layout;

internal static partial class RichTextLayoutFragmenter
{
    /// <summary>按真实行框构造安全片段；旧模式合并显式段落，固定组件高度的末片仍遵守原裁剪边界。</summary>
    internal static IReadOnlyList<RichTextLayoutFragment> CreateMeasuredFragments(RichTextLayoutContent content, double componentHeight)
    {
        if (content.MeasuredLines is not { } lines) return [];
        IEnumerable<IReadOnlyList<RichTextMeasuredLine>> groups = content.OldBreakStyle
            ? lines.GroupBy(line => line.ParagraphIndex).Select(group => (IReadOnlyList<RichTextMeasuredLine>)group.ToArray())
            : lines.Select(line => (IReadOnlyList<RichTextMeasuredLine>)new[] { line });
        List<RichTextLayoutFragment> fragments = []; double top = 0;
        foreach (var group in groups)
        {
            double remaining = componentHeight - top;
            if (remaining <= .0001) break;
            double height = group.Sum(line => line.Height);
            fragments.Add(new(string.Empty, top, Math.Min(height, remaining), group));
            top += height;
        }
        return fragments;
    }
}
