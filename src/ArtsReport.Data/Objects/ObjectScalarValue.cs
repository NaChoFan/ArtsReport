namespace ArtsReport.Data;

/// <summary>架构发现与行解析共用的已知标量闭集；不反射成员，不把任意宿主结构体或其ToString结果当作标量。</summary>
internal static class ObjectScalarValue
{
    /// <summary>已知值通过Value列保留原CLR对象；byte[]是单行二进制值，其他集合不因此成为标量。</summary>
    internal static bool IsScalar(Type type)
    {
        Type valueType = Nullable.GetUnderlyingType(type) ?? type;
        return valueType.IsEnum || valueType == typeof(byte[]) || valueType == typeof(Guid) ||
            valueType == typeof(DateTimeOffset) || valueType == typeof(DateOnly) || valueType == typeof(TimeOnly) || valueType == typeof(TimeSpan) ||
            Type.GetTypeCode(valueType) is TypeCode.Boolean or TypeCode.Char or TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or
                TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal or TypeCode.DateTime or TypeCode.String;
    }
}
