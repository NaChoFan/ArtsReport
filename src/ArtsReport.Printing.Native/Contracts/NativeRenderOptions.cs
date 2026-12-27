namespace ArtsReport.Printing.Native;

/// <summary>
/// 表示 Native 渲染入口使用的选项。
/// </summary>
public sealed class NativeRenderOptions
{
    /// <summary>
    /// 获取或设置模板文件名，用于识别 JSON/XML/FRX 格式。
    /// </summary>
    public string TemplateFileName { get; set; } = "report.artsreport.json";

    /// <summary>
    /// 获取或设置运行时数据源名称。
    /// </summary>
    public string? DataSourceName { get; set; }

    /// <summary>获取或设置本次运行参数；null使用模板默认值，显式条目覆盖同名默认值，不修改模板。</summary>
    public Dictionary<string, string?>? Parameters { get; set; }
}
