using System.Collections;
using System.Reflection;
using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class ObjectDataGraph
{
    /// <inheritdoc />
    public void Validate(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = new Execution(this, context, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReportDataTable>> ResolveAsync(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Execution run = new(this, context, cancellationToken);
        return Task.FromResult<IReadOnlyList<ReportDataTable>>(run.Read());
    }

    /// <summary>业务行、身份计数、读取器及结果仅属于当前批次，不留在图注册对象中。</summary>
    private sealed class Execution
    {
        private readonly ObjectDataGraph _graph;
        private readonly CancellationToken _token;
        private readonly HashSet<Node> _needed = [];
        private readonly Dictionary<Node, ReportDataTable> _tables = [];
        private readonly Dictionary<Node, ObjectDataSourceResolver.SelectedRowReader> _readers = [];
        private readonly Dictionary<Node, Node[]> _children;
        private readonly Dictionary<Node, Dictionary<object, List<object?>>> _collections = [];
        private long _rowId;

        /// <summary>完整预检注册祖先、关系与保留字段，随后才允许业务枚举。</summary>
        internal Execution(ObjectDataGraph graph, ReportObjectDataBatchContext context, CancellationToken token)
        {
            _graph = graph; _token = token;
            foreach (ReportDataSource source in context.Sources)
            {
                token.ThrowIfCancellationRequested();
                Node node = graph._nodes.SingleOrDefault(item => string.Equals(item.Name, source.Name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ReportDataSourceException("对象图收到未发现的数据源路径，不能忽略为成功空表。");
                ValidateFields(node, source);
                ReportDataSource selected = new() { Name = source.Name, Fields = source.Fields.Where(field =>
                    !field.Name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(field.Expression)).ToList() };
                var reader = new ObjectDataSourceResolver.SelectedRowReader(selected, token);
                if (HasCollectionMember(node, reader))
                    throw new ReportDataSourceException("对象图集合属性必须通过子数据源读取，不能作为字段路径展开。");
                _readers.Add(node, reader); _tables.Add(node, new() { Name = source.Name });
                for (Node? ancestor = node; ancestor is not null; ancestor = ancestor.Parent) _needed.Add(ancestor);
            }
            foreach (Node node in _needed)
            {
                token.ThrowIfCancellationRequested();
                if (!context.RegisteredSources.Any(source => string.Equals(source.Name, node.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new ReportDataSourceException("对象图所需祖先已删除或被其他运行绑定替换，请重新注册完整图。");
                if (node.Parent is not null) ValidateRelation(node, context.Relations);
            }
            _children = _needed.Where(node => node.Parent is not null).GroupBy(node => node.Parent!)
                .ToDictionary(group => group.Key, group => group.ToArray());
        }

        /// <summary>根只枚举一次，字符串根归一为整段；foreach保证正常、异常或取消时释放枚举器。</summary>
        internal IReadOnlyList<ReportDataTable> Read()
        {
            if (_tables.Count == 0) return [];
            IEnumerable rows = _graph._source is string text ? new[] { text } : _graph._source;
            foreach (object? item in rows) Visit(_graph._nodes[0], item, null);
            _token.ThrowIfCancellationRequested();
            return _tables.Values.ToArray();
        }

        /// <summary>身份按行出现递增，不按对象引用或自然键去重；只读取需要的分支。</summary>
        private void Visit(Node node, object? item, long? parentId)
        {
            _token.ThrowIfCancellationRequested();
            if (++_rowId > _graph._maximumRows) throw new ReportDataSourceException("对象图超过本次行出现次数上限，未返回截断数据。");
            long id = _rowId;
            Type expected = Nullable.GetUnderlyingType(node.RowType) ?? node.RowType;
            if ((item is not null && !expected.IsInstanceOfType(item)) || (item is null && expected.IsValueType && Nullable.GetUnderlyingType(node.RowType) is null))
                throw new ReportDataSourceException("对象图实际行类型与注册声明不符。");
            // 缓存属于本次父行出现；字段路径和兄弟集合共享，子行进入Visit时创建自己的缓存。
            ObjectDataSourceResolver.RowValueCache values = new();
            if (_tables.TryGetValue(node, out ReportDataTable? table)) table.Rows.Add(Project(node, item, (id, parentId), values));
            if (item is null || !_children.TryGetValue(node, out Node[]? children)) return;
            foreach (Node child in children)
            {
                object? collection = ReadCollection(child.CollectionPath!, item, values);
                if (collection is null) continue;
                if (collection is not IEnumerable sequence) throw new ReportDataSourceException("对象图子集合属性没有返回可枚举集合。");
                ReadChildren(child, sequence, id);
            }
        }

        /// <summary>同一路径复用同一子序列时只枚举一次，但每次父行出现仍分配全新子行身份，缓存不跨本次解析。</summary>
        private void ReadChildren(Node child, IEnumerable sequence, long parentId)
        {
            if (!_collections.TryGetValue(child, out var cache)) _collections.Add(child, cache = new(ReferenceEqualityComparer.Instance));
            if (cache.TryGetValue(sequence, out var rows))
            {
                foreach (object? row in rows) Visit(child, row, parentId);
                return;
            }
            List<object?> items = [];
            foreach (object? row in sequence) { items.Add(row); Visit(child, row, parentId); }
            cache.Add(sequence, items);
        }

        /// <summary>只投影启用字段所需根成员，路径及逐行getter缓存复用正式读取器，保留CLR类型。</summary>
        private ReportDataRow Project(Node node, object? item, (long Id, long? ParentId) identity, ObjectDataSourceResolver.RowValueCache values)
        {
            ReportDataRow row = new(); var reader = _readers[node];
            if (ObjectScalarValue.IsScalar(node.RowType)) row.Set("Value", item);
            else if (item is not null)
                foreach (string name in reader.RootMembers)
                    if (node.Properties.TryGetValue(name, out PropertyInfo? property)) row.Set(name, values.Read(property, item, _token));
            row.Set(RowIdentityField, identity.Id); if (identity.ParentId.HasValue) row.Set(ParentIdentityField, identity.ParentId.Value);
            return reader.Apply(ObjectScalarValue.IsScalar(node.RowType) ? row : item, row, _token, values);
        }

        /// <summary>只走发现阶段选定的公开属性链；共享字段缓存，null中间对象不读取更深getter。</summary>
        private object? ReadCollection(PropertyInfo[] path, object item, ObjectDataSourceResolver.RowValueCache values)
        {
            object? current = item;
            foreach (PropertyInfo property in path)
            {
                _token.ThrowIfCancellationRequested();
                if (current is null) break;
                current = values.Read(property, current, _token);
            }
            return current;
        }
    }
}
