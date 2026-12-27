using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 为 CSV 与 XML 文本数据源提供统一的字段声明标量转换，复用核心参数默认值解析规则。
/// </summary>
internal static class TextScalarValueParser
{
    /// <summary>
    /// 将文本值按字段声明类型转换为标量；空白文本对非文本类型返回 null，未声明或文本类型保持原文。
    /// </summary>
    public static object? Parse(string? rawText, ReportDataField? field, string sourceName)
    {
        if (rawText is null) return null;
        if (field is null || string.IsNullOrWhiteSpace(field.DataType)) return rawText;

        string normalized = field.DataType.Trim().TrimEnd('?');
        if (normalized.StartsWith("System.", StringComparison.OrdinalIgnoreCase)) normalized = normalized[7..];
        if (normalized.Equals("String", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Object", StringComparison.OrdinalIgnoreCase))
        {
            return rawText;
        }

        if (string.IsNullOrWhiteSpace(rawText)) return null;

        try
        {
            return ReportParameterDefaultValue.Parse(new ReportParameter
            {
                Name = field.Name,
                DataType = field.DataType,
                DefaultValue = rawText.Trim(),
            });
        }
        catch (FormatException exception)
        {
            throw new ReportDataSourceException(
                $"数据源 {sourceName} 的字段 {field.Name} 无法读取为声明的 {field.DataType} 类型。",
                exception);
        }
    }
}
