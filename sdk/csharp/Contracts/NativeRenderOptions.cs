using System.Text.Json.Serialization;

namespace ArtsReport.NativeSdk;

/// <summary>
/// 表示 HTML 预览和 PDF 导出使用的 Native 渲染选项。
/// </summary>
public sealed class NativeRenderOptions
{
    /// <summary>
    /// 获取或设置模板文件名，用于判断JSON、XML或FRX格式；null省略字段，保留原生默认JSON格式。
    /// </summary>
    [JsonPropertyName("templateFileName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TemplateFileName { get; set; }

    /// <summary>
    /// 获取或设置运行时数据源名称。
    /// </summary>
    [JsonPropertyName("dataSourceName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataSourceName { get; set; }

    /// <summary>获取或设置本次预览/导出参数；null保留模板默认值，参数值不作为模板脚本执行。</summary>
    [JsonPropertyName("parameters")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string?>? Parameters { get; set; }
}
