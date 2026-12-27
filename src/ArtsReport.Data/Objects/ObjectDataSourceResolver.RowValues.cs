using System.Reflection;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class ObjectDataSourceResolver
{
    /// <summary>单行出现的共享成员缓存，供既有字段路径与对象图集合链复用；不能放到注册对象或跨行缓存。</summary>
    internal sealed class RowValueCache
    {
        internal Dictionary<object, MemberValues> Members { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>合并已经读取的根投影，不丢弃同一行其他路径的已缓存值，完整字典不会降级为反射对象。</summary>
        internal void Seed(object original, ReportDataRow row, bool complete)
        {
            if (!Members.TryGetValue(original, out MemberValues? values))
                Members.Add(original, values = new(complete, new(StringComparer.OrdinalIgnoreCase)));
            foreach (string name in row.FieldNames) values.Values[name] = row.Get(name);
            if (complete && !values.Complete) Members[original] = new(true, values.Values);
        }

        /// <summary>已选定的公开属性只读一次；getter前后都观察取消，真实异常保留在InnerException，不输出业务值。</summary>
        internal object? Read(PropertyInfo property, object item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Members.TryGetValue(item, out MemberValues? members))
                Members.Add(item, members = new(false, new(StringComparer.OrdinalIgnoreCase)));
            if (members.Values.TryGetValue(property.Name, out object? value)) return value;
            try { value = property.GetValue(item); }
            catch (TargetInvocationException error) { throw new ReportDataSourceException("对象业务属性读取失败。", error.InnerException ?? error); }
            token.ThrowIfCancellationRequested();
            members.Values[property.Name] = value;
            return value;
        }
    }

    /// <summary>完整结构化行与不完整DTO投影共用缓存状态，缓存只属于一次行出现。</summary>
    internal sealed record MemberValues(bool Complete, Dictionary<string, object?> Values);
}
