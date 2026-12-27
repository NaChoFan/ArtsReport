using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>普通绑定替换图节点后，仅退役其后代，父及兄弟绑定继续有效；占位器不保存旧业务对象。</summary>
    private void RetireGraphBinding(string sourceName)
    {
        foreach (string reference in _retiredGraphSources.Where(pair => string.Equals(pair.Value, sourceName, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
            _retiredGraphSources.Remove(reference);
        foreach (var registration in _graphs.ToArray())
        {
            string? replaced = registration.Value.Sources.FirstOrDefault(pair => string.Equals(pair.Value, sourceName, StringComparison.OrdinalIgnoreCase)).Key;
            if (replaced is null) continue;
            foreach (var node in registration.Value.Sources.Where(pair => InGraph(pair.Key, replaced)).ToArray())
            {
                registration.Value.Sources.Remove(node.Key);
                if (string.Equals(node.Key, replaced, StringComparison.OrdinalIgnoreCase)) continue;
                _data.ObjectSources[node.Value] = RetiredGraphSource.Instance; _data.InlineJsonSources.Remove(node.Value);
                _retiredGraphSources[node.Key] = node.Value; RemoveTableIdentity(node.Value);
            }
            if (registration.Value.Sources.Count == 0) _graphs.Remove(registration.Key);
        }
    }

    /// <summary>准备前拒绝手工改名或未知路径使图失联；正式Load通过独立事务迁移身份，不能直接改模型绕过。</summary>
    private void ValidateGraphDocument(ReportDocument document)
    {
        foreach (var graph in _graphs)
            if (document.DataSources.Any(source => source.ReferenceName is { } reference && InGraph(reference, graph.Key) && !graph.Value.KnownReferences.Contains(reference)))
                throw new InvalidOperationException("模板新增了尚未注册的对象图路径，请重新注册完整图；不能回退查询模板来源。");
        foreach (var source in _graphs.Values.SelectMany(graph => graph.Sources))
        {
            var matches = document.DataSources.Where(item => string.Equals(item.ReferenceName, source.Key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1 || !string.Equals(matches[0].Name, source.Value, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("模板改变了活动对象图身份；请通过模板加载或重新注册迁移，不能继续使用旧绑定或回退SQL。");
        }
        foreach (var graph in _graphs.Values)
        {
            HashSet<string> active = new(graph.Sources.Values, StringComparer.OrdinalIgnoreCase);
            _ = PlanGraphBands(document, graph.Edges.Where(edge => active.Contains(edge.Parent) && active.Contains(edge.Child)), allowAssignment: false);
        }
        foreach (var source in _retiredGraphSources)
            if (document.DataSources.Any(item => string.Equals(item.ReferenceName, source.Key, StringComparison.OrdinalIgnoreCase) && !string.Equals(item.Name, source.Value, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("模板改变了退役图源名称；请通过模板加载迁移保护标记或Clear重注册，不能绕过失效保护。");
    }

    /// <summary>释放注册身份记录；不Dispose宿主业务对象，实际选项绑定由Clear或无活动准备的Dispose清除。</summary>
    private void ClearGraphRegistrations() { _graphs.Clear(); _retiredGraphSources.Clear(); }

    /// <summary>新实例加载已保存图模板也必须重建生成身份，不能用普通JSON中的空/旧键冒充本次行身份。</summary>
    private void ValidateSavedGraphBindings()
    {
        if (Document.DataSources.Any(source => source.Enabled && _data.ObjectSources.TryGetValue(source.Name, out object? binding) && binding is RetiredGraphSource)) return;
        foreach (ReportDataRelation edge in Document.DataRelations.Where(edge => edge.Enabled &&
                     (edge.ReferenceName?.StartsWith("__ArtsReportRelation_", StringComparison.OrdinalIgnoreCase) == true
                      || edge.Name?.StartsWith("__ArtsReportRelation_", StringComparison.OrdinalIgnoreCase) == true
                      || edge.ParentColumns == ObjectDataGraph.RowIdentityField && edge.ChildColumns == ObjectDataGraph.ParentIdentityField)))
        {
            if (!Document.DataSources.Any(source => source.Enabled && string.Equals(source.Name, edge.ChildDataSourceName, StringComparison.OrdinalIgnoreCase))) continue;
            _data.ObjectSources.TryGetValue(edge.ParentDataSourceName, out object? parent);
            _data.ObjectSources.TryGetValue(edge.ChildDataSourceName, out object? child);
            if (parent is RetiredGraphSource || child is RetiredGraphSource) continue; // 由无业务引用标记统一给出退役错误。
            if (parent is not ObjectDataGraph || !ReferenceEquals(parent, child))
                throw new ReportDataSourceException("启用的图生成关系需要父子源注册同一RegisterObjectGraph；普通数据须显式移除或禁用旧生成关系，不能使用空/旧身份键。");
        }
    }

    /// <summary>无业务引用的退役标记，在所有源读取前失败，绝不能把旧从表当成空表或查询模板SQL。</summary>
    private sealed class RetiredGraphSource : IReportObjectDataBatch, IReportObjectDataBatchPreflight
    {
        internal static RetiredGraphSource Instance { get; } = new();
        /// <inheritdoc />
        public void Validate(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ReportDataSourceException("对象图后代绑定已因祖先替换退役；请重新注册完整图、显式替换该源或禁用对应数据源。");
        }
        /// <inheritdoc />
        public Task<IReadOnlyList<ReportDataTable>> ResolveAsync(ReportObjectDataBatchContext context, CancellationToken cancellationToken = default)
        {
            Validate(context, cancellationToken); throw new InvalidOperationException("退役标记不能读取业务数据。");
        }
    }
}
