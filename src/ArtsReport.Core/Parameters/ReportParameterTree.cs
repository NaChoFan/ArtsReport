namespace ArtsReport.Core;

/// <summary>统一参数树的完整路径、查询和增补规则，不保存运行值或持有父对象引用。</summary>
public static class ReportParameterTree
{
    /// <summary>获取允许的实际节点深度；根为1，超限明确拒绝而非截断。</summary>
    public const int MaximumDepth = 64;
    /// <summary>获取每份模板的参数节点预算，防止循环或过大模型失控。</summary>
    public const int MaximumNodes = 4096;

    /// <summary>按先序返回完整名称与原定义，保留旧平面点号名；重复完整路径、共享节点、循环及超预算均拒绝。</summary>
    public static IReadOnlyList<(string FullName, ReportParameter Parameter)> Enumerate(IEnumerable<ReportParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        List<(string FullName, ReportParameter Parameter)> result = [];
        HashSet<ReportParameter> visited = new(ReferenceEqualityComparer.Instance);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        Stack<(ReportParameter Parameter, string Parent, int Depth)> pending = new();
        ReportParameter[] roots = parameters.Take(MaximumNodes + 1).ToArray();
        if (roots.Length > MaximumNodes) throw new InvalidOperationException("参数树超过节点预算。");
        foreach (ReportParameter parameter in Enumerable.Reverse(roots)) pending.Push((parameter, "", 1));
        while (pending.TryPop(out var entry))
        {
            ReportParameter parameter = entry.Parameter;
            if (parameter is null || !visited.Add(parameter)) throw new InvalidOperationException("参数树包含空节点、共享节点或循环引用。");
            if (entry.Depth > MaximumDepth || result.Count >= MaximumNodes) throw new InvalidOperationException("参数树超过深度或节点预算。");
            ArgumentException.ThrowIfNullOrWhiteSpace(parameter.Name);
            string name = entry.Parent.Length == 0 ? parameter.Name : entry.Parent + "." + parameter.Name;
            if (!names.Add(name)) throw new InvalidOperationException("参数完整名称重复或与旧平面点号名称冲突。");
            result.Add((name, parameter));
            if (parameter.Parameters is null) throw new InvalidOperationException("参数子集合不能为空引用。");
            if (result.Count + pending.Count + parameter.Parameters.Count > MaximumNodes) throw new InvalidOperationException("参数树超过节点预算。");
            foreach (ReportParameter child in parameter.Parameters.AsEnumerable().Reverse()) pending.Push((child, name, entry.Depth + 1));
        }
        return result;
    }

    /// <summary>按完整名称忽略大小写查找原定义；不按叶子名跨父节点猜测，不修改模板。</summary>
    public static ReportParameter? Find(IEnumerable<ReportParameter> parameters, string name)
        => Enumerate(parameters).FirstOrDefault(entry => string.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase)).Parameter;

    /// <summary>查询或补齐完整路径；先验证再一次挂接新分支，旧平面点号定义优先复用，失败不留下半条路径。</summary>
    public static ReportParameter GetOrAdd(List<ReportParameter> parameters, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var entries = Enumerate(parameters);
        ReportParameter? found = entries.FirstOrDefault(entry => string.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase)).Parameter;
        if (found is not null) return found;
        string[] parts = name.Split('.');
        if (parts.Any(string.IsNullOrWhiteSpace) || parts.Length > MaximumDepth) throw new ArgumentException("参数路径必须由非空名称组成且不超过深度预算。", nameof(name));
        ReportParameter? parent = null; int matched = 0;
        for (int count = parts.Length - 1; count > 0; count--)
        {
            string prefix = string.Join('.', parts.Take(count));
            parent = entries.FirstOrDefault(entry => string.Equals(entry.FullName, prefix, StringComparison.OrdinalIgnoreCase)).Parameter;
            if (parent is not null) { matched = count; break; }
        }
        if (entries.Count + parts.Length - matched > MaximumNodes) throw new InvalidOperationException("参数树超过节点预算。");
        ReportParameter branch = new() { Name = parts[matched] }, leaf = branch;
        foreach (string part in parts.Skip(matched + 1)) { ReportParameter child = new() { Name = part }; leaf.Parameters.Add(child); leaf = child; }
        // 新分支构造完成才写入原树；不把运行时value写进DefaultValue。
        (parent?.Parameters ?? parameters).Add(branch);
        return leaf;
    }
}
