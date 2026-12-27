using ArtsReport.Layout;

namespace ArtsReport.Export.Common;

internal sealed partial class SkiaRichTextBlock
{
    /// <summary>导出平台无关的毫米视觉行副本，不把本机资源交给布局或分页。</summary>
    internal IReadOnlyList<RichTextMeasuredLine> GetMeasuredLines() => _lines.Select(line =>
    {
        var copy = line.Source.Clone();
        copy.Height = line.Source.Height > 0 ? line.Source.Height : line.Envelope.Height / _unitsPerPoint * 25.4 / 72;
        return copy;
    }).ToArray();

    /// <summary>分页后的行直接绘制，不重新解析完整RTF、折行或求值；固定行距沿用布局毫米值。</summary>
    private static SkiaRichTextBlock FromMeasuredLines(IReadOnlyList<RichTextMeasuredLine> measured, LayoutComponent style, float scale)
    {
        List<RichLine> lines = [];
        try
        {
            foreach (var snapshot in measured)
            {
                if (!double.IsFinite(snapshot.Height) || snapshot.Height <= 0 || snapshot.Height * 72 / 25.4 * scale > float.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(measured), "富文本快照高度必须为可绘制的正有限值。");
                var line = CreateLine(snapshot.Runs, style, scale);
                line.Source.Height = snapshot.Height; line.Source.ParagraphIndex = snapshot.ParagraphIndex;
                lines.Add(line);
            }
            return new(lines, scale);
        }
        catch { foreach (var line in lines) line.Dispose(); throw; }
    }
}
