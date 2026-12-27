using System.Globalization;
using System.Text.Json;

namespace ArtsReport.Data;

/// <summary>按模板声明读取JSON标量，不反射未知类型，不依赖操作系统区域推测日期。</summary>
internal static partial class JsonSchemaValueReader
{
    /// <summary>已知声明返回类型值或null；未知类型沿用历史推断。非法值不在异常中回显原文。</summary>
    internal static bool TryRead(JsonElement element, string dataType, out object? value)
    {
        string type = dataType.Trim().ToLowerInvariant();
        if (type.EndsWith('?')) type = type[..^1];
        if (type.StartsWith("system.", StringComparison.Ordinal)) type = type[7..];
        if (TryReadNumber(element, type, out value)) return true;
        if (type is not ("datetime" or "datetimeoffset" or "dateonly" or "timeonly" or "timespan" or "guid" or "bool" or "boolean"))
            return false;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (type is "bool" or "boolean")
        {
            if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new FormatException("布尔字段必须提供JSON布尔值或null。");
            value = element.GetBoolean();
            return true;
        }
        if (element.ValueKind != JsonValueKind.String)
            throw new FormatException("日期、时间及标识符字段必须提供约定格式的JSON字符串或null。");

        string text = element.GetString()!;
        value = type switch
        {
            "datetime" when element.TryGetDateTime(out DateTime date) => date,
            "datetimeoffset" when HasExplicitOffset(text) && element.TryGetDateTimeOffset(out DateTimeOffset offset) => offset,
            "dateonly" when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) => day,
            "timeonly" when TimeOnly.TryParseExact(text, "HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time) => time,
            "timespan" when TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out TimeSpan duration) => duration,
            "guid" when Guid.TryParseExact(text, "D", out Guid identifier) => identifier,
            _ => null,
        };
        if (value is null) throw new FormatException("字段内容不符合声明类型的固定格式或范围。");
        return true;
    }

    /// <summary>DateTimeOffset必须自带偏移，不用服务器本地时区填补业务数据缺失的信息。</summary>
    private static bool HasExplicitOffset(string text) => text.EndsWith('Z') ||
        (text.Length >= 6 && text[^6] is '+' or '-' && text[^3] == ':');
}
