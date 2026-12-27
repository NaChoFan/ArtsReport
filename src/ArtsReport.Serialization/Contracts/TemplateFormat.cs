namespace ArtsReport.Serialization;

/// <summary>
/// 定义报表模板格式。
/// </summary>
public enum TemplateFormat
{
    /// <summary>
    /// 自动根据文件名或内容识别模板格式。
    /// </summary>
    Auto,

    /// <summary>
    /// JSON 模板格式。
    /// </summary>
    Json,

    /// <summary>
    /// XML 模板格式。
    /// </summary>
    Xml,

    /// <summary>
    /// FastReport FRX 模板格式。
    /// </summary>
    Frx,
}
