using System.Globalization;

namespace ArtsReport.Core;

/// <summary>将模板中的文本默认值转换为声明的常用标量类型；不反射或执行自定义类型。</summary>
public static class ReportParameterDefaultValue
{
    /// <summary>按固定区域及格式解析默认值。null保持空，String/Object保持原文；其他未知或非法非空值明确失败。</summary>
    /// <param name="parameter">参数声明；不会修改声明或默认值文本。</param>
    /// <returns>声明类型的标量值或null，不对调用方显式覆盖值做转换。</returns>
    /// <exception cref="FormatException">默认值不符合声明类型、固定格式或范围。错误不含原值及底层解析异常。</exception>
    public static object? Parse(ReportParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        if (parameter.DefaultValue is not string text) return null;
        string type = parameter.DataType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (type.EndsWith('?')) type = type[..^1];
        if (type.StartsWith("system.", StringComparison.Ordinal)) type = type[7..];
        if (type is "string" or "object") return text;
        // 禁止组分隔符/本地区域猜测；各分支先装箱，避免整数及decimal被共同浮点类型吞精度。
        const NumberStyles integer = NumberStyles.Integer;
        const NumberStyles real = NumberStyles.Float;
        var culture = CultureInfo.InvariantCulture;
        object? value = type switch
        {
            "byte" when byte.TryParse(text, integer, culture, out var x) => (object)x,
            "sbyte" when sbyte.TryParse(text, integer, culture, out var x) => (object)x,
            "short" or "int16" when short.TryParse(text, integer, culture, out var x) => (object)x,
            "ushort" or "uint16" when ushort.TryParse(text, integer, culture, out var x) => (object)x,
            "int" or "int32" when int.TryParse(text, integer, culture, out var x) => (object)x,
            "uint" or "uint32" when uint.TryParse(text, integer, culture, out var x) => (object)x,
            "long" or "int64" when long.TryParse(text, integer, culture, out var x) => (object)x,
            "ulong" or "uint64" when ulong.TryParse(text, integer, culture, out var x) => (object)x,
            "decimal" when decimal.TryParse(text, real, culture, out var x) => (object)x,
            "float" or "single" when float.TryParse(text, real, culture, out var x) && float.IsFinite(x) => (object)x,
            "double" when double.TryParse(text, real, culture, out var x) && double.IsFinite(x) => (object)x,
            "bool" or "boolean" when bool.TryParse(text, out var x) => (object)x,
            "datetime" when DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"], culture, DateTimeStyles.RoundtripKind, out var x) => (object)x,
            "datetimeoffset" when HasOffset(text) && DateTimeOffset.TryParseExact(text,
                ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"], culture, DateTimeStyles.AssumeUniversal, out var x) => (object)x,
            "dateonly" when DateOnly.TryParseExact(text, "yyyy-MM-dd", culture, DateTimeStyles.None, out var x) => (object)x,
            "timeonly" when TimeOnly.TryParseExact(text, "HH:mm:ss.FFFFFFF", culture, DateTimeStyles.None, out var x) => (object)x,
            "timespan" when TimeSpan.TryParseExact(text, "c", culture, out var x) => (object)x,
            "guid" when Guid.TryParseExact(text, "D", out var x) => (object)x,
            _ => null,
        };
        return value ?? throw new FormatException("参数默认值不符合声明类型、固定格式或范围；请检查默认值及DataType（不支持自定义类型转换）。");
    }

    // DateTimeOffset必须显式携带偏移，不能由本机时区补全缺失业务信息。
    private static bool HasOffset(string text) => text.EndsWith('Z') ||
        (text.Length >= 6 && text[^6] is '+' or '-' && text[^3] == ':');
}
