using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>原图节点已改为普通数据后不再属于图；改名须显式提供新名绑定，不能猜测或回退原SQL。</summary>
    private void ValidateReplacedGraphLoadNames(ReportDocument document, GraphRegistration graph, IReadOnlyDictionary<string, object?> objects, IReadOnlyDictionary<string, string> json)
    {
        foreach (string reference in graph.KnownReferences.Where(reference => !graph.Sources.ContainsKey(reference) && !_retiredGraphSources.ContainsKey(reference)))
        {
            var before = Document.DataSources.Where(source => string.Equals(source.ReferenceName, reference, StringComparison.OrdinalIgnoreCase)).ToArray();
            var after = document.DataSources.Where(source => string.Equals(source.ReferenceName, reference, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (before.Length != 1 || after.Length != 1 || string.Equals(before[0].Name, after[0].Name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!json.ContainsKey(after[0].Name) && (!objects.TryGetValue(after[0].Name, out object? value) || value is ObjectDataGraph or RetiredGraphSource))
                throw new InvalidOperationException("已改为普通数据的原图节点发生改名，请先显式注册新名称绑定；不能隐式迁移其他数据或回退SQL。");
        }
    }

    /// <summary>加载只按稳定引用确认所有者；启用节点不能凭旧名称猜测，缺少禁用节点时只补无查询的新定义。</summary>
    private Dictionary<string, ReportDataSource> ResolveLoadGraphTargets(ReportDocument document, GraphRegistration previous)
    {
        Dictionary<string, ReportDataSource> result = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> occupied = new(document.DataSources.Select(source => source.Name).Concat(_data.ObjectSources.Keys).Concat(_data.InlineJsonSources.Keys), StringComparer.OrdinalIgnoreCase);
        var definitions = previous.Provider.CreateDataSources();
        foreach (var owned in previous.Sources)
        {
            if (!_data.ObjectSources.TryGetValue(owned.Value, out object? binding) || !ReferenceEquals(binding, previous.Provider))
                throw new InvalidOperationException("原对象图绑定所有者已改变，不能迁移未知数据。");
            ReportDataSource[] matches = document.DataSources.Where(source => string.Equals(source.ReferenceName, owned.Key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1) throw new InvalidOperationException("新模板图ReferenceName重复，不能唯一迁移。");
            if (matches.Length == 0)
            {
                var old = Document.DataSources.Where(source => string.Equals(source.ReferenceName, owned.Key, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (old.Length != 1 || old[0].Enabled) throw new InvalidOperationException("新模板缺少原启用图节点，不能按名称猜测或丢弃明细。");
                var added = definitions.Single(source => string.Equals(source.ReferenceName, owned.Key, StringComparison.OrdinalIgnoreCase));
                added.Name = UniqueGraphLoadName(added.Name, occupied); document.DataSources.Add(added); matches = [added];
            }
            if (document.DataSources.Count(source => string.Equals(source.Name, matches[0].Name, StringComparison.OrdinalIgnoreCase)) != 1)
                throw new InvalidOperationException("新模板内部源名存在大小写冲突，不能迁移图绑定。");
            result.Add(owned.Key, matches[0]);
        }
        return result;
    }

    /// <summary>只修复已确认所有权的旧/新端点名称；关系列不自动改写，错误由统一Data校验拒绝。</summary>
    private static void PrepareLoadGraphRelations(ReportDocument document, GraphRegistration previous, IReadOnlyList<ReportDataRelation> edges)
    {
        var old = previous.Provider.CreateRelations().ToDictionary(edge => edge.ReferenceName, StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataRelation edge in edges)
        {
            ReportDataRelation? existing = ResolveRegisteredRelation(document, edge.ReferenceName);
            if (existing is null)
            {
                if (document.DataRelations.Any(other => string.Equals(other.Name, edge.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("新模板关系名属于其他注册域，不能占用。");
                document.DataRelations.Add(edge); continue;
            }
            ArgumentException.ThrowIfNullOrWhiteSpace(existing.Name);
            var before = old[edge.ReferenceName];
            if (!SameLoadEndpoint(existing.ParentDataSourceName, before.ParentDataSourceName, edge.ParentDataSourceName)
                || !SameLoadEndpoint(existing.ChildDataSourceName, before.ChildDataSourceName, edge.ChildDataSourceName))
                throw new InvalidOperationException("新模板图关系端点不属于原/新图节点，不能重定向到其他数据源。");
            existing.ReferenceName = edge.ReferenceName;
            existing.ParentDataSourceName = edge.ParentDataSourceName; existing.ChildDataSourceName = edge.ChildDataSourceName;
        }
    }

    /// <summary>端点必须是已经确认的旧名或新名，不以别名/相似名称猜测。</summary>
    private static bool SameLoadEndpoint(string actual, string before, string after) => string.Equals(actual, before, StringComparison.OrdinalIgnoreCase) || string.Equals(actual, after, StringComparison.OrdinalIgnoreCase);

    /// <summary>显式结构预检临时启用关系，实际加载保留模板禁用状态，不在加载时触发业务读取。</summary>
    private static ReportDataRelation CopyEnabledRelation(ReportDataRelation edge) => new()
    {
        Name = edge.Name, ReferenceName = edge.ReferenceName, Enabled = true, ParentDataSourceName = edge.ParentDataSourceName,
        ChildDataSourceName = edge.ChildDataSourceName, ParentColumns = edge.ParentColumns, ChildColumns = edge.ChildColumns,
    };

    /// <summary>只预留元数据名称，不注册业务源，不碰其他运行绑定。</summary>
    private static string UniqueGraphLoadName(string proposed, HashSet<string> occupied)
    {
        string candidate = proposed;
        for (int suffix = 2; !occupied.Add(candidate); suffix++) candidate = proposed + suffix;
        return candidate;
    }

    /// <summary>属于普通源的运行绑定不能被图加载隐式覆盖，名称交换只限整组已拥有图槽位。</summary>
    private static void EnsureLoadBindingFree(string name, IReadOnlyDictionary<string, object?> objects, IReadOnlyDictionary<string, string> json)
    {
        if (objects.ContainsKey(name) || json.ContainsKey(name)) throw new InvalidOperationException("新图内部名与普通运行绑定冲突，请先明确重新注册，不能覆盖其他数据。");
    }
}
