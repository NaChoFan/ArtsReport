using System.Xml.Linq;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>已验证的单段数字定义，独立保留是否包含数值和百分比缩放语义，供完整多段规划。</summary>
/// <param name="Definition">未命名原生数字样式。</param>
/// <param name="HasNumber">是否包含数值/日期/时间字段；空段/纯文字段为false。</param>
/// <param name="Percent">未引用的百分号是否要求原生百分比样式。</param>
internal sealed record OdsNumericFormatSection(XElement Definition, bool HasNumber, bool Percent)
{
    /// <summary>首部显式比较条件；null由完整多段规划选择原有默认条件。</summary>
    internal string? Condition { get; init; }

    /// <summary>是否明确给了格式正文，区分只有条件的自动General与引用空串等显式空显示。</summary>
    internal bool HasSourceBody { get; init; } = true;

    /// <summary>是否存在未引用/转义的真实@；General别名不能据此把普通数字段改判为省写文字段。</summary>
    internal bool HasAtPlaceholder { get; init; }

    /// <summary>该段的原生值编码语义；纯文字、普通数值和百分比为None。</summary>
    internal OdsTemporalValueKind TemporalKind { get; init; }
}
