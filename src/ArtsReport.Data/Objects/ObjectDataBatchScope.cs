using System.Diagnostics.CodeAnalysis;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>只属于一次Resolve的对象批次计划和结果；按提供者引用分组，绝不使用宿主Equals合并注册域。</summary>
internal sealed class ObjectDataBatchScope
{
    private readonly Dictionary<IReportObjectDataBatch, List<ReportDataSource>> _groups = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IReportObjectDataBatch, Dictionary<string, ReportDataTable>> _results = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, IReportObjectDataBatch> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly ReportDataRelation[] _relations;

    /// <summary>在任何提供者运行前冻结完整注册域；请求只含启用源，快照不携带SQL、原文件路径和凭据。</summary>
    internal ObjectDataBatchScope(IEnumerable<ReportDataSource> sources, ReportDataResolveOptions options, IEnumerable<ReportDataRelation> relations)
    {
        _relations = relations.Select(CopyRelation).ToArray();
        foreach (ReportDataSource source in sources)
        {
            if (!options.ObjectSources.TryGetValue(source.Name, out object? value) || value is not IReportObjectDataBatch batch) continue;
            // 禁用祖先的双绑定不能作为图的有效注册域；启用双绑定由统一入口预检拒绝。
            if (options.InlineJsonSources.ContainsKey(source.Name)) continue;
            if (!_groups.TryGetValue(batch, out var members)) _groups.Add(batch, members = []);
            if (!_bindings.TryAdd(source.Name, batch))
                throw new ReportDataSourceException("对象批次存在大小写重复的数据源名称。");
            members.Add(Snapshot(source));
        }
    }

    /// <summary>使用解析开始时的批次绑定，不因提供者回调改变宿主字典而拆散已冻结的组。</summary>
    internal bool TryGetBatch(string name, [NotNullWhen(true)] out IReportObjectDataBatch? batch) => _bindings.TryGetValue(name, out batch);

    /// <summary>所有启用组先作纯元数据预检，避免图祖先失效前已执行其他模板SQL。</summary>
    internal void Validate(ReportParameterBag parameters, CancellationToken token)
    {
        foreach (var group in _groups)
        {
            token.ThrowIfCancellationRequested();
            if (group.Value.Any(source => source.Enabled) && group.Key is IReportObjectDataBatchPreflight validator)
                validator.Validate(CreateContext(group.Value, parameters), token);
        }
        token.ThrowIfCancellationRequested();
    }

    /// <summary>每次预检/读取都交付独立快照，不能借回调修改内部组计划。</summary>
    private ReportObjectDataBatchContext CreateContext(List<ReportDataSource> members, ReportParameterBag parameters) => new(
        Array.AsReadOnly(members.Select(Snapshot).ToArray()), parameters, Array.AsReadOnly(_relations.Select(CopyRelation).ToArray()));

    /// <summary>解析一次组并校验完整结果后才缓存；失败或取消不会发布任何本组表，也不自动重试。</summary>
    internal async Task<ReportDataTable> ResolveAsync(IReportObjectDataBatch batch, string name, ReportParameterBag parameters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_results.TryGetValue(batch, out var cached)) return cached[name];
        List<ReportDataSource> members = _groups[batch];
        // 先冻结期望名称，再交出可变快照，防止提供者修改名称后绕过完整性校验。
        HashSet<string> expected = new(members.Where(item => item.Enabled).Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
        var tables = await batch.ResolveAsync(CreateContext(members, parameters), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (tables is null) throw new ReportDataSourceException("对象批次返回了null表集合。");
        Dictionary<string, ReportDataTable> results = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataTable table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (table is null || string.IsNullOrWhiteSpace(table.Name) || !expected.Contains(table.Name) || results.ContainsKey(table.Name))
                throw new ReportDataSourceException("对象批次结果存在空表、额外表或大小写重复表名。");
            results.Add(table.Name, CopyTable(table, cancellationToken));
        }
        if (results.Count != expected.Count) throw new ReportDataSourceException("对象批次结果缺少请求的数据表，不能用空表代替解析失败。");
        cancellationToken.ThrowIfCancellationRequested();
        _results.Add(batch, results);
        return results[name];
    }

    /// <summary>复制结果外壳和行字段，后续计算不反写提供者行；不深拷贝复杂字段业务对象。</summary>
    private static ReportDataTable CopyTable(ReportDataTable table, CancellationToken cancellationToken)
    {
        if (table.Rows is null) throw new ReportDataSourceException("对象批次的数据行集合不能为null。");
        ReportDataTable copy = new() { Name = table.Name };
        foreach (ReportDataRow row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row is null) throw new ReportDataSourceException("对象批次不能包含null数据行。");
            copy.Rows.Add(new(row.FieldNames.ToDictionary(field => field, row.Get, StringComparer.OrdinalIgnoreCase)));
        }
        foreach (var value in table.OutputParameters) copy.OutputParameters.Add(value.Key, value.Value);
        return copy;
    }

    /// <summary>仅复制对象读取所需元数据，避免泄露模板SQL或借可变字段列表改写模板。</summary>
    private static ReportDataSource Snapshot(ReportDataSource source) => new()
    {
        Name = source.Name, Alias = source.Alias, ReferenceName = source.ReferenceName,
        Enabled = source.Enabled, Kind = ReportDataSourceKind.Object,
        Fields = source.Fields.Select(field => new ReportDataField
        {
            Name = field.Name, Alias = field.Alias, ReferenceName = field.ReferenceName, Enabled = field.Enabled,
            DisplayName = field.DisplayName, DataType = field.DataType, Path = field.Path, Expression = field.Expression,
        }).ToList(),
    };

    /// <summary>每个提供者拿到独立关系快照，不能影响后续组或原模板。</summary>
    private static ReportDataRelation CopyRelation(ReportDataRelation relation) => new()
    {
        Name = relation.Name, ReferenceName = relation.ReferenceName, Enabled = relation.Enabled,
        ParentDataSourceName = relation.ParentDataSourceName, ChildDataSourceName = relation.ChildDataSourceName,
        ParentColumns = relation.ParentColumns, ChildColumns = relation.ChildColumns,
    };
}
