namespace ArtsReport.Core;

/// <summary>
/// 定义图片来源类型。
/// </summary>
public enum PictureSourceKind
{
    /// <summary>
    /// 本地或服务端文件路径。
    /// </summary>
    Path,

    /// <summary>
    /// HTTP 或 HTTPS 图片地址。
    /// </summary>
    Url,

    /// <summary>
    /// Base64 编码图片内容。
    /// </summary>
    Base64,

    /// <summary>
    /// 数据字段中的图片内容。
    /// </summary>
    DataField,
}
