namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>图片元数据明确声明的原图物理尺寸；不等同于报表的96dpi布局尺寸。</summary>
/// <param name="Width">原图宽度，正有限毫米值。</param>
/// <param name="Height">原图高度，正有限毫米值。</param>
internal sealed record OdsImagePhysicalSize(double Width, double Height);
