using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>新文档是解析器私有对象，可先补齐其图结构；旧绑定/文档直到整批成功前均不修改。</summary>
    private GraphLoadTransition PlanGraphLoad(ReportDocument document)
    {
        HashSet<string> owned = new(_graphs.Values.SelectMany(graph => graph.Sources.Values).Concat(_retiredGraphSources.Values), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, object?> objects = new(_data.ObjectSources, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> json = new(_data.InlineJsonSources, StringComparer.OrdinalIgnoreCase);
        foreach (string name in owned) { objects.Remove(name); json.Remove(name); }
        Dictionary<string, GraphRegistration> graphs = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _graphs)
        {
            if (document.DataSources.Any(source => source.ReferenceName is { } reference && InGraph(reference, pair.Key) && !pair.Value.KnownReferences.Contains(reference)))
                throw new InvalidOperationException("新模板增加了未注册图路径，请明确重新注册完整图后再切换。");
            GraphRegistration previous = pair.Value;
            ValidateReplacedGraphLoadNames(document, previous, objects, json);
            Dictionary<string, ReportDataSource> targets = ResolveLoadGraphTargets(document, previous);
            HashSet<string> occupied = new(document.DataSources.Select(source => source.Name).Concat(objects.Keys).Concat(json.Keys), StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in previous.Provider.CreateDataSources())
            {
                string reference = definition.ReferenceName!;
                // 已被普通数据覆盖的节点不再属于图。给潜在未使用节点独立名，绝不重新认领普通绑定。
                names[reference] = targets.TryGetValue(reference, out var target) ? target.Name : UniqueGraphLoadName("__ArtsReportUnbound_" + Convert.ToHexString(Encoding.UTF8.GetBytes(reference)), occupied);
            }
            ObjectDataGraph mapped = previous.Provider.WithDataSourceNames(names);
            foreach (var target in targets)
            {
                EnsureLoadBindingFree(target.Value.Name, objects, json);
                var definition = mapped.CreateDataSources().Single(source => string.Equals(source.ReferenceName, target.Key, StringComparison.OrdinalIgnoreCase));
                target.Value.Fields = mapped.PrepareRegistrationFields(new() { Name = target.Value.Name, Fields = MergeGraphFields(target.Value, definition) }).ToList();
            }
            HashSet<string> active = new(targets.Values.Select(source => source.Name), StringComparer.OrdinalIgnoreCase);
            var edges = mapped.CreateRelations().Where(edge => active.Contains(edge.ParentDataSourceName) && active.Contains(edge.ChildDataSourceName)).ToArray();
            PrepareLoadGraphRelations(document, previous, edges);
            mapped.ValidateRegistration(targets.Values.Select(source => new ReportDataSource { Name = source.Name, Enabled = true, Fields = source.Fields }).ToArray(), document.DataRelations.Select(CopyEnabledRelation).ToArray());
            GraphBandEdge[] bandEdges = edges.Select(edge => new GraphBandEdge(edge.ParentDataSourceName, edge.ChildDataSourceName, edge.ReferenceName)).ToArray();
            foreach (var change in PlanGraphBands(document, bandEdges, allowAssignment: true)) change.Band.RelationName = change.Relation;
            foreach (var target in targets) objects.Add(target.Value.Name, mapped);
            graphs.Add(pair.Key, new(targets.ToDictionary(target => target.Key, target => target.Value.Name, StringComparer.OrdinalIgnoreCase), bandEdges, previous.KnownReferences, mapped));
        }
        Dictionary<string, string> retired = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _retiredGraphSources)
        {
            var matches = document.DataSources.Where(source => string.Equals(source.ReferenceName, pair.Key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 0) continue; // 模板已删除退役节点，不把它的旧名套到新域上。
            if (matches.Length != 1 || document.DataSources.Count(source => string.Equals(source.Name, matches[0].Name, StringComparison.OrdinalIgnoreCase)) != 1)
                throw new InvalidOperationException("退役图源在新模板中不唯一，不能迁移保护标记。");
            EnsureLoadBindingFree(matches[0].Name, objects, json);
            objects.Add(matches[0].Name, RetiredGraphSource.Instance); retired.Add(pair.Key, matches[0].Name);
        }
        return new(objects, json, graphs, retired);
    }

    /// <summary>只在元数据准备成功后替换选项字典，允许旧图名称整体交换，不覆盖普通绑定。</summary>
    private void CommitGraphLoad(GraphLoadTransition next)
    {
        _data.ObjectSources = next.Objects; _data.InlineJsonSources = next.Json;
        _graphs.Clear(); foreach (var pair in next.Graphs) _graphs.Add(pair.Key, pair.Value);
        _retiredGraphSources.Clear(); foreach (var pair in next.Retired) _retiredGraphSources.Add(pair.Key, pair.Value);
    }

    /// <summary>预检产生的私有字典，不包含新增业务行缓存。</summary>
    private sealed record GraphLoadTransition(Dictionary<string, object?> Objects, Dictionary<string, string> Json,
        Dictionary<string, GraphRegistration> Graphs, Dictionary<string, string> Retired);
}
