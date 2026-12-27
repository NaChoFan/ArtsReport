using System.Collections;
using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Integration;

public partial class Report
{
    private readonly Dictionary<string, GraphRegistration> _graphs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _retiredGraphSources = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>注册强类型业务对象图，默认新源禁用，保留已有名称/字段配置/启用状态；整组元数据预检成功才提交，不枚举行或调用getter。</summary>
    /// <param name="data">宿主拥有的具体类型业务序列，当前自动图要求JIT保留业务成员。</param>
    /// <param name="name">稳定根注册路径，例如Clinic.Orders。</param>
    /// <param name="maximumDepth">初始属性发现深度，根为1，复杂属性与集合均消耗一层，1到16；已有模板需要的更深路径继续发现，不静默截断。</param>
    /// <remarks>这是本产品层级入口，不冒充FastReport商业RegisterData带层级重载的全部类型/描述器/转换事件。失败保留旧注册与准备快照。</remarks>
    public void RegisterObjectGraph(IEnumerable data, string name, int maximumDepth = 3)
    {
        ThrowIfDisposed(); EnsurePreparationIdle(); ArgumentNullException.ThrowIfNull(data); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (maximumDepth is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(maximumDepth));
        // 注册路径比较忽略大小写，但生成关系使用路径编码；复用首次注册/模板原拼写，避免仅改调用大小写就另造关系。
        string? registered = _graphs.Keys.FirstOrDefault(root => string.Equals(root, name, StringComparison.OrdinalIgnoreCase));
        string[] templateRoots = Document.DataSources.Where(source => string.Equals(source.ReferenceName, name, StringComparison.OrdinalIgnoreCase)).Select(source => source.ReferenceName!).ToArray();
        if (templateRoots.Length > 1) throw new ArgumentException("模板根ReferenceName不唯一，不能注册对象图。", nameof(name));
        name = registered ?? templateRoots.SingleOrDefault() ?? name;
        if (_graphs.Keys.Any(root => !string.Equals(root, name, StringComparison.OrdinalIgnoreCase) && (InGraph(root, name) || InGraph(name, root))))
            throw new ArgumentException("对象图注册域与另一活动图重叠，不能抢占其他域。", nameof(name));
        string[] saved = Document.DataSources.Select(source => source.ReferenceName).Where(reference => reference is not null && InGraph(reference, name)).Cast<string>().ToArray();
        int neededDepth = saved.Select(reference => reference[name.Length..].Count(character => character == '.') + 1).DefaultIfEmpty(1).Max();
        ObjectDataGraph discovered = ObjectDataGraph.Create(data, name, Math.Max(maximumDepth, neededDepth));
        var definitions = discovered.CreateDataSources();
        if (saved.Any(reference => !definitions.Any(source => string.Equals(source.ReferenceName, reference, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("已有模板包含当前业务类型无法发现的图路径，请先修正模板或显式解除旧图，不能忽略明细。", nameof(data));
        List<ReportDataSource> candidates = [.. Document.DataSources];
        Dictionary<string, ReportDataSource> targets = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataSource definition in definitions)
        {
            string reference = definition.ReferenceName!;
            ReportDataSource target = ResolveRegisteredSource(reference, reference[(reference.LastIndexOf('.') + 1)..], candidates);
            if (targets.Values.Contains(target) || candidates.Any(other => !ReferenceEquals(other, target) && string.Equals(other.Name, target.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("对象图源映射不唯一，请明确ReferenceName及内部名称。");
            targets.Add(reference, target); if (!candidates.Contains(target)) candidates.Add(target);
        }
        ObjectDataGraph mapped = discovered.WithDataSourceNames(targets.ToDictionary(pair => pair.Key, pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase));
        var fields = definitions.ToDictionary(definition => definition.ReferenceName!, definition => mapped.PrepareRegistrationFields(new()
        {
            Name = targets[definition.ReferenceName!].Name, Fields = MergeGraphFields(targets[definition.ReferenceName!], definition),
        }).ToList(), StringComparer.OrdinalIgnoreCase);
        var edges = mapped.CreateRelations();
        var existingEdges = edges.ToDictionary(edge => edge.ReferenceName, edge => ResolveRegisteredRelation(edge.ReferenceName), StringComparer.OrdinalIgnoreCase);
        foreach (var edge in edges)
            if (Document.DataRelations.Any(other => !ReferenceEquals(other, existingEdges[edge.ReferenceName]) && string.Equals(other.Name, edge.ReferenceName, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("对象图稳定关系引用与其他关系名称冲突，不能占用其他注册域。");
        mapped.ValidateRegistration(targets.Select(pair => new ReportDataSource { Name = pair.Value.Name, Enabled = true, Fields = fields[pair.Key] }).ToArray(), edges);
        GraphBandEdge[] bandEdges = edges.Select(edge => new GraphBandEdge(edge.ParentDataSourceName, edge.ChildDataSourceName, edge.ReferenceName)).ToArray();
        // 用拟提交的关系模型规划带引用，预检阶段不修改原带或原关系。
        ReportDocument staged = new() { Pages = Document.Pages, DataRelations = edges.Select(edge => new ReportDataRelation
        {
            Name = existingEdges[edge.ReferenceName]?.Name ?? edge.Name, ReferenceName = edge.ReferenceName,
        }).ToList() };
        var bandChanges = PlanGraphBands(staged, bandEdges, allowAssignment: true);

        // 以下只提交已经完成预检的元数据与绑定，不执行宿主代码；旧有效字段/源对象保持身份。
        foreach (var pair in targets)
        {
            ReportDataSource target = pair.Value;
            if (!Document.DataSources.Contains(target)) Document.DataSources.Add(target);
            target.ReferenceName = pair.Key; target.Fields = fields[pair.Key];
            _data.ObjectSources[target.Name] = mapped; _data.InlineJsonSources.Remove(target.Name); RemoveTableIdentity(target.Name);
            _retiredGraphSources.Remove(pair.Key);
        }
        foreach (var edge in edges) ApplyRelation(edge);
        foreach (var change in bandChanges) change.Band.RelationName = change.Relation;
        _graphs[name] = new(targets.ToDictionary(pair => pair.Key, pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase), bandEdges, new HashSet<string>(targets.Keys, StringComparer.OrdinalIgnoreCase), mapped);
    }

    /// <summary>字段只增补；保留已有Alias/类型/Path/计算配置，身份是否合法由Data图统一校验，避免复制判断。</summary>
    private static List<ReportDataField> MergeGraphFields(ReportDataSource target, ReportDataSource definition) =>
        [.. target.Fields, .. definition.Fields.Where(field => !target.Fields.Any(existing => string.Equals(existing.Name, field.Name, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>仅将确切根或点分后代视为同一注册域，防止Orders与Orders2混用。</summary>
    private static bool InGraph(string reference, string root) => string.Equals(reference, root, StringComparison.OrdinalIgnoreCase) || reference.StartsWith(root + ".", StringComparison.OrdinalIgnoreCase);

    /// <summary>保存活动绑定身份及同一提供者引用用于加载迁移，不复制或缓存业务行；整图退役/清空时一起释放。</summary>
    private sealed record GraphRegistration(Dictionary<string, string> Sources, IReadOnlyList<GraphBandEdge> Edges, IReadOnlySet<string> KnownReferences, ObjectDataGraph Provider);
}
