namespace ArtsReport.Layout;

public static partial class RichTextPlainTextConverter
{
    /// <summary>检查实际显示快照是否包含字符底色，供不支持该样式的格式在导出前明确诊断。</summary>
    /// <param name="content">本次布局富文本；明确关闭RTF转换时按纯文本降级，不检查字符格式。</param>
    /// <returns>至少一个非换行字符（包括空格/TAB）具有显式底色时为真，空行占位不计。</returns>
    public static bool HasRtfCharacterBackground(RichTextLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.IsRtf && content.ConvertRichText && GetRtfDisplayRuns(content)
            .Any(run => run.Background is not null && run.Text.Any(character => character is not '\r' and not '\n'));
    }

    /// <summary>获取本次布局实际显示的RTF片段；分页快照优先于完整原文，防止每页重新输出整篇RTF。</summary>
    /// <param name="content">富文本布局内容。</param>
    /// <returns>独立样式片段，视觉行之间含明确换行。</returns>
    public static IReadOnlyList<RichTextLayoutRun> GetRtfDisplayRuns(RichTextLayoutContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.MeasuredLines is not { } lines) return ParseRtfRuns(content.Content, content.PicturesInParagraph);
        List<RichTextLayoutRun> result = [];
        for (int index = 0; index < lines.Count; index++)
        {
            result.AddRange(lines[index].Runs.Select(run => run.WithText(run.Text)));
            if (index + 1 < lines.Count) result.Add((lines[index].Runs.LastOrDefault() ?? new()).WithText("\n"));
        }
        return result;
    }
}
