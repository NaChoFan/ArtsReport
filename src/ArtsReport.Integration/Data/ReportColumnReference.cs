using ArtsReport.Core;

namespace ArtsReport.Integration;

/// <summary>只解析字典声明与标准运行路径，不查询表或复制关系索引；值仍由已有上下文/关系导航器读取。</summary>
internal sealed record ReportColumnReference(ReportDataField Field, string ValuePath)
{
    internal static ReportColumnReference? Resolve(ReportDocument document, ReportExecutionContext context, string qualified)
    {
        var prefixes = document.DataSources.SelectMany(source => new[]
        {
            (Source: source, Prefix: source.Name, Alias: false),
            (Source: source, Prefix: source.Alias ?? "", Alias: true),
        }).Where(item => item.Prefix.Length > 0 && qualified.StartsWith(item.Prefix + ".", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (prefixes.Length == 0) return null;
        int longest = prefixes.Max(item => item.Prefix.Length);
        var best = prefixes.Where(item => item.Prefix.Length == longest).ToArray();
        if (best.Any(item => item.Alias)) best = best.Where(item => item.Alias).ToArray();
        ReportDataSource[] sources = best.Select(item => item.Source).Distinct().ToArray();
        if (sources.Length != 1) throw new InvalidOperationException("限定列名的数据源别名不唯一，请先修正字典。");
        ReportDataSource source = sources[0];
        if (!source.Enabled || !string.Equals(source.Name, context.CurrentDataSourceName, StringComparison.OrdinalIgnoreCase)) return null;
        string remaining = qualified[(longest + 1)..];
        List<string> navigation = [];
        while (remaining.Length > 0)
        {
            ReportDataField? field = FindField(source, remaining);
            if (field is not null)
                return field.Enabled ? new(field, string.Join('.', navigation.Append(string.IsNullOrWhiteSpace(field.Path) ? field.Name : field.Path))) : null;
            int dot = remaining.IndexOf('.');
            if (dot <= 0) return null;
            string parent = remaining[..dot];
            ReportDataRelation[] relations = document.DataRelations.Where(relation => relation.Enabled &&
                string.Equals(relation.ChildDataSourceName, source.Name, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(relation.Name, parent, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(relation.ParentDataSourceName, parent, StringComparison.OrdinalIgnoreCase) ||
                 document.DataSources.Any(item => string.Equals(item.Name, relation.ParentDataSourceName, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(item.Alias, parent, StringComparison.OrdinalIgnoreCase)))).ToArray();
            if (relations.Length == 0) return null;
            if (relations.Length > 1) throw new InvalidOperationException("限定列名的父关系不唯一，请明确关系名称。");
            ReportDataRelation selected = relations[0];
            ReportDataSource? parentSource = document.FindDataSource(selected.ParentDataSourceName);
            if (parentSource is null || !parentSource.Enabled) return null;
            navigation.Add(string.IsNullOrWhiteSpace(selected.Name) ? selected.ParentDataSourceName : selected.Name);
            source = parentSource; remaining = remaining[(dot + 1)..];
        }
        return null;
    }

    private static ReportDataField? FindField(ReportDataSource source, string name)
    {
        ReportDataField[] fields = source.Fields.Where(field => string.Equals(field.Alias, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (fields.Length == 0) fields = source.Fields.Where(field => string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (fields.Length == 0) fields = source.Fields.Where(field => string.Equals(field.Path, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (fields.Length > 1) throw new InvalidOperationException("限定列名的字段声明不唯一，请修正字典。");
        return fields.FirstOrDefault();
    }
}
