namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>一份经过完整位图验证的不可变包资源，像素尺寸只用于物理定位，内容不重新编码。</summary>
/// <param name="Path">工作簿内稳定相对路径。</param>
/// <param name="Mime">由实际编码确定的媒体类型。</param>
/// <param name="Content">本次导出持有的原始字节快照。</param>
/// <param name="PixelWidth">实际解码宽度。</param>
/// <param name="PixelHeight">实际解码高度。</param>
internal sealed record OdsImageResource(string Path, string Mime, byte[] Content, int PixelWidth, int PixelHeight)
{
    /// <summary>获取明确元数据声明的原图物理尺寸；null表示未知，不能在需要原生裁剪时猜测DPI。</summary>
    internal OdsImagePhysicalSize? PhysicalSize { get; init; }
}
