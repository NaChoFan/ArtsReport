using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class ObjectDataSourceResolver
{
    /// <summary>单次源解析的类型元数据缓存；业务对象/值缓存仅活到当前行结束，不跨行/批次或放全局。</summary>
    private sealed class ObjectFieldPathReader(string sourceName, IReadOnlyList<ReportPathBinding> bindings)
    {
        private readonly Dictionary<Type, IReadOnlyDictionary<string, PropertyInfo>> _properties = [];

        /// <summary>始终从原始根投影查路径，新增别名不能成为后续路径的输入；结果是独立行，不改宿主对象/字典。</summary>
        internal ReportDataRow Apply(object? original, ReportDataRow row, CancellationToken token, RowValueCache? sharedValues = null)
        {
            if (bindings.Count == 0) return row;
            if (original is not null && original is not (IDictionary or IDictionary<string, object?> or IReadOnlyDictionary<string, object?> or ReportDataRow))
                RejectNonObject(original, bindings[0]);
            RowValueCache cache = sharedValues ?? new();
            // 当循环路径回到根对象时，同样复用已读取的根getter，不能暗中再读取一次业务状态。
            if (original is not null) cache.Seed(original, row, complete: sharedValues is null);
            ReportDataRow result = new(CopyValues(row));
            foreach (ReportPathBinding binding in bindings)
            {
                token.ThrowIfCancellationRequested();
                object? value = Resolve(row, binding, cache, token);
                result.Set(binding.Path, value);
                if (binding.BindAlias) result.Set(binding.Field.Name, value);
            }
            return result;
        }

        /// <summary>完整扁平键优先；缺失/null为空，路径长度受共享计划约束，不递归展开数组或子表。</summary>
        private object? Resolve(ReportDataRow root, ReportPathBinding binding, RowValueCache cache, CancellationToken token)
        {
            if (root.TryGet(binding.Path, out object? flat)) return flat;
            object? current = root;
            foreach (string segment in binding.Segments)
            {
                token.ThrowIfCancellationRequested();
                if (current is null) return null;
                current = ReadMember(current, segment, binding, cache, token);
            }
            return current;
        }

        /// <summary>字典不反射；具体DTO只读取声明路径选中的公开getter，共享对象成员在本行内只读取一次。</summary>
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Unknown DTO reflection is guarded by RuntimeFeature.IsDynamicCodeSupported; AOT callers use explicit field dictionaries or projections, not unknown POCO paths.")]
        private object? ReadMember(object current, string name, ReportPathBinding binding, RowValueCache cache, CancellationToken token)
        {
            if (current is ReportDataRow row) return row.Get(name);
            if (!cache.Members.TryGetValue(current, out MemberValues? members))
            {
                if (TryCreateStructuredRow(current, out ReportDataRow? structured)) members = new(true, CopyValues(structured!));
                else
                {
                    RejectNonObject(current, binding);
                    if (!RuntimeFeature.IsDynamicCodeSupported)
                        throw new ReportDataSourceException("Native AOT/无动态代码宿主的嵌套字段路径必须使用字段字典/ReportDataRow/显式投影，不支持反射未知业务对象。");
                    members = new(false, new(StringComparer.OrdinalIgnoreCase));
                }
                cache.Members.Add(current, members);
            }
            if (members.Values.TryGetValue(name, out object? value)) return value;
            if (members.Complete) return null;
            token.ThrowIfCancellationRequested();
            value = ReadReflectedMember(current, name, cache, token);
            token.ThrowIfCancellationRequested();
            members.Values[name] = value;
            return value;
        }

        /// <summary>元数据按当前解析缓存，属性可见性/歧义使用与字段发现、根行反射同一政策。</summary>
        [RequiresUnreferencedCode("嵌套DTO属性要求宿主保留成员；裁剪/AOT使用明确字段字典或投影。")]
        private object? ReadReflectedMember(object current, string name, RowValueCache cache, CancellationToken token)
        {
            Type type = current.GetType();
            if (!_properties.TryGetValue(type, out IReadOnlyDictionary<string, PropertyInfo>? members))
            {
                members = ObjectRowProperties.GetReadable(type).ToDictionary(property => property.Name, StringComparer.OrdinalIgnoreCase);
                _properties.Add(type, members);
            }
            return members.TryGetValue(name, out PropertyInfo? property) ? cache.Read(property, current, token) : null;
        }

        /// <summary>中间节点不能用字符串Length/数组Count等容器实现冒充业务字段；错误不附带业务值。</summary>
        private void RejectNonObject(object current, ReportPathBinding binding)
        {
            Type type = current.GetType();
            if (current is IEnumerable || type.IsEnum || Type.GetTypeCode(type) != TypeCode.Object ||
                current is Guid or DateOnly or TimeOnly or TimeSpan)
                throw new ReportDataSourceException($"数据源 {sourceName} 的字段 {binding.Field.Name} 路径 {binding.Path} 的中间节点不是对象。");
        }

        private static Dictionary<string, object?> CopyValues(ReportDataRow row)
            => row.FieldNames.ToDictionary(name => name, row.Get, StringComparer.OrdinalIgnoreCase);

    }

    /// <summary>对象图只投影所需根成员，路径遍历及逐行getter缓存继续委托既有读取器，不复制第二套路径算法。</summary>
    internal sealed class SelectedRowReader
    {
        private readonly ObjectFieldPathReader _paths;

        /// <summary>获取本次字段所需的根成员名称，用于避开禁用字段/集合getter。</summary>
        internal IReadOnlyList<string> RootMembers { get; }

        /// <summary>使用既有字段计划解析的段，不复制点分语法；图预检可在读取前识别复杂路径中的集合。</summary>
        internal IReadOnlyList<string[]> MemberPaths { get; }

        /// <summary>只解析字段声明，不访问业务行。</summary>
        internal SelectedRowReader(ReportDataSource source, CancellationToken token)
        {
            ReportFieldBindings fields = ReportFieldBindings.Create(source, token);
            RootMembers = fields.Direct.Keys.Concat(fields.Paths.Select(path => path.Segments[0])).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            MemberPaths = fields.Direct.Keys.Select(name => new[] { name }).Concat(fields.Paths.Select(path => path.Segments)).ToArray();
            _paths = new(source.Name, fields.Paths);
        }

        /// <summary>根DTO缓存是不完整投影；循环路径返回根时允许按需读取尚未选中的公开getter。</summary>
        internal ReportDataRow Apply(object? original, ReportDataRow row, CancellationToken token, RowValueCache? values = null)
            => _paths.Apply(original, row, token, values ?? new());
    }
}
