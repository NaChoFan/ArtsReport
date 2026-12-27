using System.Text.Json.Serialization;

namespace ArtsReport.NativeSdk;

/// <summary>
/// 表示 Native PDF 打印使用的常用打印选项。
/// </summary>
public sealed class NativePrintOptions
{
    /// <summary>
    /// 获取或设置打印份数；null省略该字段，保留原生默认值，0仍传递给后端校验。
    /// </summary>
    [JsonPropertyName("copies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Copies { get; set; }

    /// <summary>
    /// 获取或设置页码范围，例如1-3；null省略字段，实际支持程度取决于打印后端。
    /// </summary>
    [JsonPropertyName("pageRange")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PageRange { get; set; }

    /// <summary>
    /// 获取或设置是否双面打印；null省略字段，显式false不得省略，实际控制仍依赖后端支持。
    /// </summary>
    [JsonPropertyName("duplex")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Duplex { get; set; }
}
