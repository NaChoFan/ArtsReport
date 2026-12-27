using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>对象/JSON共用的单次解析字段计划；只处理声明，不读取宿主行或写模板，避免两种输入路径语义漂移。</summary>
internal sealed record ReportFieldBindings(IReadOnlyDictionary<string, ReportDataField> Direct, IReadOnlyList<ReportPathBinding> Paths)
{
    /// <summary>点分路径只拆分一次；同名叶子不生成歧义短名，禁用字段不参与绑定，深度最多64段。</summary>
    internal static ReportFieldBindings Create(ReportDataSource source, CancellationToken token)
    {
        Dictionary<string, int> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataField field in source.Fields)
        {
            token.ThrowIfCancellationRequested();
            if (field.Enabled) names[field.Name] = names.GetValueOrDefault(field.Name) + 1;
        }
        Dictionary<string, ReportDataField> direct = new(StringComparer.OrdinalIgnoreCase);
        List<ReportPathBinding> paths = [];
        foreach (ReportDataField field in source.Fields)
        {
            token.ThrowIfCancellationRequested();
            if (!field.Enabled) continue;
            string path = field.Path?.Trim() ?? string.Empty;
            if (path.Length == 0 || (!path.Contains('.') && string.Equals(path, field.Name, StringComparison.OrdinalIgnoreCase)))
            {
                direct[field.Name] = field;
                continue;
            }
            string[] segments = path.Split('.');
            if (segments.Length > 64 || segments.Any(string.IsNullOrWhiteSpace))
                throw new ReportDataSourceException($"数据源 {source.Name} 的字段 {field.Name} 路径包含空节点或超过64层限制。");
            paths.Add(new(field, path, segments, names[field.Name] == 1));
        }
        return new(direct, paths);
    }
}

/// <summary>完整路径始终绑定，唯一的启用字段名称才能额外作为别名；不将显示Alias当作内部名称。</summary>
internal sealed record ReportPathBinding(ReportDataField Field, string Path, string[] Segments, bool BindAlias);
