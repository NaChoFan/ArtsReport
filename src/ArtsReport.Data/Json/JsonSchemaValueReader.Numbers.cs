using System.Text.Json;

namespace ArtsReport.Data;

internal static partial class JsonSchemaValueReader
{
    /// <summary>已知数值声明返回true；未知类型留给历史推断。空值保留，非法声明值明确失败。</summary>
    private static bool TryReadNumber(JsonElement element, string type, out object? value)
    {
        value = null;
        if (type is not ("byte" or "sbyte" or "short" or "int16" or "ushort" or "uint16" or
            "int" or "int32" or "uint" or "uint32" or "long" or "int64" or "ulong" or "uint64" or
            "float" or "single" or "double" or "decimal")) return false;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind != JsonValueKind.Number) throw new FormatException("声明数值类型的字段必须提供JSON数值或null。");

        // 每个分支显式装箱，不能让switch先推断共同数值类型，破坏Int64/Decimal精度。
        value = type switch
        {
            "byte" => (object)element.GetByte(),
            "sbyte" => (object)element.GetSByte(),
            "short" or "int16" => (object)element.GetInt16(),
            "ushort" or "uint16" => (object)element.GetUInt16(),
            "int" or "int32" => (object)element.GetInt32(),
            "uint" or "uint32" => (object)element.GetUInt32(),
            "long" or "int64" => (object)element.GetInt64(),
            "ulong" or "uint64" => (object)element.GetUInt64(),
            "float" or "single" => (object)element.GetSingle(),
            "double" => (object)element.GetDouble(),
            _ => (object)element.GetDecimal(),
        };
        if (value is float single && !float.IsFinite(single) || value is double number && !double.IsFinite(number))
            throw new FormatException("数值超出有限浮点范围。");
        return true;
    }
}
