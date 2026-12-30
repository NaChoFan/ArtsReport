using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>富文本测量、验证及动态高度的唯一布局入口。</summary>
internal static class ReportRichTextMeasurement
{
    /// <summary>在最终样式解析后测量一次；源模板只读，缺少宿主能力或关闭转换时保持旧行为。</summary>
    internal static void Apply(ReportComponent source, LayoutComponent target, ReportLayoutOptions options)
    {
        if (source is not RichTextObject || target.Content is not RichTextLayoutContent { IsRtf: true, ConvertRichText: true } content
            || options.TextMeasurer is not IReportRichTextMeasurer provider) return;
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        var measured = provider.MeasureRichText(content, target);
        if (measured is null || measured.Count == 0) throw new ReportLayoutException("富文本测量必须返回至少一个视觉行。");
        List<RichTextMeasuredLine> snapshot = []; double requiredHeight = 0; int paragraph = 0;
        foreach (var line in measured)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            if (line is null || !double.IsFinite(line.Height) || line.Height <= 0 || line.ParagraphIndex < paragraph
                || line.Runs is null || line.Runs.Any(run => run is null || run.Text is null || run.Text.IndexOfAny(['\r', '\n']) >= 0))
                throw new ReportLayoutException("富文本视觉行必须具有正有限毫米高度、有序非负段落和有效文字片段。");
            paragraph = line.ParagraphIndex; requiredHeight += line.Height; snapshot.Add(line.Clone());
        }
        // 原生编辑器的末尾显式空段还有一行光标留量。仅扩展组件的可增长边界，不追加正文、逻辑行或换行符。
        if (snapshot[^1].Runs is { Count: > 0 } tail && tail[^1].ParagraphAlignment is not null
            && tail.All(run => run.Text.Length == 0))
            requiredHeight += (tail[^1].FontSize ?? target.FontSize ?? 10) * 25.4 / 72 * 1.35 + LayoutUnitConverter.PixelsToMillimeters(1);
        if (!double.IsFinite(requiredHeight)) throw new ReportLayoutException("富文本视觉行总高度超出有限数值范围。");
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        content.MeasuredLines = snapshot;
        double height = target.Bounds.Height;
        if (source.CanGrow && requiredHeight > height) height = requiredHeight;
        if (source.CanShrink && requiredHeight < height) height = requiredHeight;
        target.Bounds = target.Bounds with { Height = height };
    }
}
