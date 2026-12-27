using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>业务序列类型架构发现，不枚举行、调用getter或缓存业务实例；已知标量用Value，未知业务属性仅JIT反射。</summary>
public static class ObjectDataSchema
{
    /// <summary>从数组或唯一IEnumerable泛型行类型发现Value或公开可读属性；新定义独立返回，不修改宿主序列。</summary>
    /// <param name="source">宿主拥有的序列；不可通过读取首行猜类型，空强类型序列同样有效。</param>
    /// <returns>已知标量的Value或JIT平面属性字段；字典/数据行/未知object行不猜字段。AOT仅自动发现已知字符串/标量数组，不是嵌套子表发现。</returns>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Unknown business reflection is restricted to dynamic-code hosts. AOT callers use explicit projections/dictionaries; no inferred schema is promised without preserved members.")]
    public static IReadOnlyList<ReportDataField> DiscoverFields(IEnumerable source)
    {
        ArgumentNullException.ThrowIfNull(source);
        // 字符串在解析器中归一为整段单行；数组元素类型属于运行时结构信息，不读取未知类型属性。
        if (source is string) return ScalarFields(typeof(string));
        Type sequence = source.GetType();
        if (sequence.IsArray && sequence.GetElementType() is { } element && ObjectScalarValue.IsScalar(element)) return ScalarFields(element);
        if (!RuntimeFeature.IsDynamicCodeSupported) return [];
        return DiscoverReflectedFields(sequence);
    }

    /// <summary>仅查看声明的集合/行类型，不能通过首行或属性访问引入注册副作用；裁剪调用须显式投影。</summary>
    [RequiresUnreferencedCode("业务对象架构发现要求保留集合接口和行类型公开属性；裁剪/AOT宿主请使用显式字段字典。")]
    private static IReadOnlyList<ReportDataField> DiscoverReflectedFields(Type sequenceType)
    {
        Type? row = GetRowType(sequenceType);
        return row is null ? [] : DiscoverRowFields(row);
    }

    /// <summary>共享强类型序列元素发现；不枚举或调用宿主getter，拒绝多个不一致的元素接口。</summary>
    [RequiresUnreferencedCode("集合泛型接口要求保留元数据；AOT不能自动发现未知对象图。")]
    internal static Type? GetRowType(Type sequenceType)
    {
        Type[] types = sequenceType.IsArray ? [sequenceType.GetElementType()!] : sequenceType.GetInterfaces()
            .Append(sequenceType).Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Select(type => type.GetGenericArguments()[0]).Distinct().ToArray();
        if (types.Length > 1) throw new ReportDataSourceException("业务序列存在多个不同的泛型行类型，请使用明确类型或显式投影。");
        // 接口可由显式私有实现提供属性，当前实际行读取不承诺该契约；不能发现一份无法一致消费的架构。
        return types.Length == 0 ? null : types[0];
    }

    /// <summary>平面发现和对象图共用元素字段架构与可空类型命名规则。</summary>
    [RequiresUnreferencedCode("业务对象属性要求保留元数据；AOT使用显式字典或投影。")]
    internal static IReadOnlyList<ReportDataField> DiscoverRowFields(Type row)
    {
        if (row == typeof(object) || row.IsInterface) return [];
        if (ObjectScalarValue.IsScalar(row)) return ScalarFields(row);
        if (typeof(IDictionary).IsAssignableFrom(row) || typeof(IDictionary<string, object?>).IsAssignableFrom(row) || typeof(IReadOnlyDictionary<string, object?>).IsAssignableFrom(row) || row == typeof(ReportDataRow)) return [];
        return ObjectRowProperties.GetReadable(row).Select(property => new ReportDataField
        {
            Name = property.Name,
            // 统一输出可理解的可空标量声明，避免CLR泛型全名使后续JSON覆盖把Decimal降为double。
            DataType = GetDataTypeName(property.PropertyType),
        }).ToArray();
    }

    /// <summary>同一类型命名规则用于属性与Value，保留可空声明，便于后续JSON覆盖复用严格金额读取。</summary>
    private static string GetDataTypeName(Type type) => Nullable.GetUnderlyingType(type) is { } inner
        ? (inner.FullName ?? inner.Name) + "?" : type.FullName ?? type.Name;

    /// <summary>只保存Value字段与类型名，不保存实例值，空序列也返回相同架构。</summary>
    private static IReadOnlyList<ReportDataField> ScalarFields(Type type) => [new() { Name = "Value", DataType = GetDataTypeName(type) }];
}

/// <summary>架构发现与反射行读取共享的成员政策，不包含业务数据，不反射私有getter/索引器/静态或不可装箱成员。</summary>
internal static class ObjectRowProperties
{
    /// <summary>只返回实例公开getter且可装箱的无参属性；先拒绝名称歧义，调用方之后才可读取业务值。</summary>
    [RequiresUnreferencedCode("未知业务对象公开属性必须由宿主保留；AOT使用显式投影。")]
    internal static PropertyInfo[] GetReadable(Type type)
    {
        PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetMethod is { IsPublic: true, IsStatic: false } && property.GetIndexParameters().Length == 0 &&
                !property.PropertyType.IsByRefLike && !property.PropertyType.IsByRef && !property.PropertyType.IsPointer).ToArray();
        if (properties.Select(property => property.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != properties.Length)
            throw new ReportDataSourceException("业务对象存在大小写或隐藏属性歧义，无法生成唯一字段；请显式投影。");
        return properties;
    }
}
