namespace ArtsReport.Serialization;

/// <summary>
/// 表示报表模板保存选项。
/// </summary>
public sealed class ReportSaveOptions
{
    /// <summary>
    /// 获取或设置输出模板格式。
    /// </summary>
    public TemplateFormat Format { get; set; } = TemplateFormat.Auto;

    /// <summary>
    /// 获取或设置是否格式化输出内容。
    /// </summary>
    public bool WriteIndented { get; set; } = true;
}
