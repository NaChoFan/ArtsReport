namespace ArtsReport.Integration;

/// <summary>已知标量按显式声明转换，不动态装载任意Type；金额不经double中转，未知业务类型保持原对象。</summary>
internal static class ReportColumnValueConverter
{
    internal static object? Convert(object? value, string? declaration, bool convertNull)
    {
        string name = declaration?.Trim().ToLowerInvariant() ?? "";
        bool nullable = name.EndsWith('?') || name.Contains("nullable", StringComparison.Ordinal);
        if (name.EndsWith('?')) name = name[..^1];
        if (name.StartsWith("system.", StringComparison.Ordinal)) name = name[7..];
        if (nullable)
        {
            int open = name.IndexOfAny(['<', '[']);
            if (open >= 0) name = name[(open + 1)..].TrimStart('[').Split([',', ']', '>'])[0].Trim();
            if (name.StartsWith("system.", StringComparison.Ordinal)) name = name[7..];
        }
        Type? type = ResolveType(name);
        if (value is null or DBNull)
        {
            if (!convertNull || nullable || type is null || type == typeof(object) || type == typeof(byte[])) return null;
            if (type == typeof(string)) return string.Empty;
            if (type == typeof(char)) return ' ';
            if (type == typeof(DateTime)) return DateTime.MinValue;
            if (type == typeof(DateTimeOffset)) return DateTimeOffset.MinValue;
            if (type == typeof(DateOnly)) return DateOnly.MinValue;
            if (type == typeof(TimeOnly)) return TimeOnly.MinValue;
            if (type == typeof(TimeSpan)) return TimeSpan.Zero;
            if (type == typeof(Guid)) return Guid.Empty;
            return System.Convert.ChangeType(0, type);
        }
        if (type is null || type.IsInstanceOfType(value) || value is not IConvertible) return value;
        try { return System.Convert.ChangeType(value, type); }
        catch (Exception error) when (error is InvalidCastException or FormatException) { return value; }
    }

    private static Type? ResolveType(string name) => name switch
    {
        "string" => typeof(string), "char" => typeof(char), "bool" or "boolean" => typeof(bool),
        "sbyte" => typeof(sbyte), "byte" => typeof(byte), "short" or "int16" => typeof(short), "ushort" or "uint16" => typeof(ushort),
        "int" or "int32" => typeof(int), "uint" or "uint32" => typeof(uint), "long" or "int64" => typeof(long), "ulong" or "uint64" => typeof(ulong),
        "float" or "single" => typeof(float), "double" => typeof(double), "decimal" => typeof(decimal),
        "datetime" => typeof(DateTime), "datetimeoffset" => typeof(DateTimeOffset), "dateonly" => typeof(DateOnly), "timeonly" => typeof(TimeOnly),
        "timespan" => typeof(TimeSpan), "guid" => typeof(Guid), "object" => typeof(object), "byte[]" => typeof(byte[]), _ => null,
    };
}
