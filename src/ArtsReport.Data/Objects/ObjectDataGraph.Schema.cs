using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class ObjectDataGraph
{
    /// <summary>对象图要求具体行类型，不反射字典容器或object/接口猜测业务结构。</summary>
    private static Type RequireRowType(Type? row)
    {
        if (!IsConcreteRowType(row))
            throw new ReportDataSourceException("自动对象图要求唯一具体业务行类型；未知object、接口、字典或无类型集合请使用显式批次投影。");
        return row!;
    }

    /// <summary>根行和复杂容器共用未知类型/字典拒绝政策，不读取实例推断类型。</summary>
    private static bool IsConcreteRowType(Type? row) => row is not null && row != typeof(object) && !row.IsInterface
        && (ObjectScalarValue.IsScalar(row) || (!typeof(IEnumerable).IsAssignableFrom(row)
            && !typeof(IDictionary<string, object?>).IsAssignableFrom(row) && !typeof(IReadOnlyDictionary<string, object?>).IsAssignableFrom(row)
            && row != typeof(ReportDataRow)));

    /// <summary>字符串和二进制是标量叶子，不能被误发现为字符/字节子集合。</summary>
    private static bool IsCollection(Type type) => !ObjectScalarValue.IsScalar(type) && typeof(IEnumerable).IsAssignableFrom(type);

    /// <summary>注册迁移与执行预检共用集合字段判定，根路径由正式字段计划解析，不另写点分规则。</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "ObjectDataGraph creation rejects hosts without dynamic code and requires preserved DTO metadata; this is the same metadata-only graph preflight.")]
    private static bool HasCollectionMember(Node node, ObjectDataSourceResolver.SelectedRowReader reader)
    {
        foreach (var path in reader.MemberPaths)
        {
            Type type = node.RowType;
            foreach (string segment in path)
            {
                if (ObjectScalarValue.IsScalar(type) || !IsConcreteRowType(type)) break;
                PropertyInfo? property = ObjectRowProperties.GetReadable(Nullable.GetUnderlyingType(type) ?? type)
                    .SingleOrDefault(member => string.Equals(member.Name, segment, StringComparison.OrdinalIgnoreCase));
                if (property is null) break;
                if (IsCollection(property.PropertyType)) return true;
                type = property.PropertyType;
            }
        }
        return false;
    }

    /// <summary>仅保存类型元数据和字段声明，不保存行值、子集合或枚举器。</summary>
    private sealed record Node(string Name, string ReferenceName, Type RowType, Node? Parent, PropertyInfo[]? CollectionPath,
        IReadOnlyDictionary<string, PropertyInfo> Properties, IReadOnlyList<ReportDataField> Fields);
}
