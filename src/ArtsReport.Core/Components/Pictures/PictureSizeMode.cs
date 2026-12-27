namespace ArtsReport.Core;

/// <summary>
/// 定义图片在组件区域内的缩放方式。
/// </summary>
public enum PictureSizeMode
{
    /// <summary>
    /// 保持原始尺寸。
    /// </summary>
    Normal,

    /// <summary>
    /// 拉伸填满组件区域。
    /// </summary>
    Stretch,

    /// <summary>
    /// 等比缩放并完整显示。
    /// </summary>
    Contain,

    /// <summary>
    /// 等比缩放并裁剪填满。
    /// </summary>
    Cover,
}
