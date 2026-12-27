namespace ArtsReport.Layout;

/// <summary>可选的RTF真实视觉行测量能力；布局只依赖抽象，不反向依赖Skia或导出器。</summary>
public interface IReportRichTextMeasurer : IReportTextMeasurer
{
    /// <summary>按最终样式和组件毫米宽度测量已求值RTF，返回可供分页及绘制复用的独立视觉行。</summary>
    /// <param name="content">已求值且启用ConvertRichText的RTF内容。</param>
    /// <param name="style">包含最终字体样式及毫米Bounds.Width的布局组件。</param>
    /// <returns>至少一行；高度为正有限毫米值，段落索引非负且不递减，Run文字不再含换行，空行也须保留。</returns>
    IReadOnlyList<RichTextMeasuredLine> MeasureRichText(RichTextLayoutContent content, LayoutComponent style);
}
