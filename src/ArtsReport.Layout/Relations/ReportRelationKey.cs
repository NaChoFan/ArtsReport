using System.Globalization;
using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>统一生成关系复合键，保证主从筛选与父表导航使用完全相同的列解析和值规范化规则。</summary>
internal static class ReportRelationKey
{
    /// <summary>解析逗号或分号分隔的关系列，并移除可选的数据源前缀。</summary>
    public static string[] ParseColumns(string columns) => columns
        .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(NormalizeColumn)
        .Where(column => column.Length > 0)
        .ToArray();

    /// <summary>仅在全部关系列实际存在时生成复合键；缺列不等于null。显式null/DBNull保留既有共同标记。</summary>
    public static bool TryCreate(ReportDataRow row, IReadOnlyList<string> columns, out string key)
    {
        key = string.Empty;
        if (columns.Count == 0) return false;
        StringBuilder builder = new();
        foreach (string column in columns)
        {
            if (!row.TryGet(column, out object? rawValue)) return false;
            // 空值使用独立类型标记，不能把业务文本"<NULL>"当作空值；null与DBNull仍按既有关系规则等价。
            if (rawValue is null or DBNull) { builder.Append("N|"); continue; }
            string value = NormalizeValue(rawValue);
            builder.Append('V').Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('|');
        }
        key = builder.ToString();
        return true;
    }

    private static string NormalizeColumn(string column)
    {
        string value = column.Trim().Trim('[', ']');
        int dot = value.LastIndexOf('.');
        return dot >= 0 ? value[(dot + 1)..] : value;
    }

    private static string NormalizeValue(object value)
    {
        return value switch
        {
            DateTime dateTime => dateTime.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset offset => offset.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }
}
