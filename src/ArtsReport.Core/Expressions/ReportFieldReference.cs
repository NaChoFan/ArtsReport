using System.Diagnostics.CodeAnalysis;

namespace ArtsReport.Core;

/// <summary>统一判断方括号字段引用的数据源前缀，供模板、设计器和执行上下文使用。</summary>
public static class ReportFieldReference
{
    /// <summary>判断内部名称能否用作字段引用的前缀。名称允许含点号，第一段不能占用保留命名空间。</summary>
    /// <param name="name">数据源内部名，不使用显示别名。</param>
    /// <returns>非空、无方括号和换行且不占用保留根名时返回真。</returns>
    public static bool CanQualifySource([NotNullWhen(true)] string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['[', ']', '\r', '\n']) >= 0) return false;
        int dot = name.IndexOf('.');
        string root = dot < 0 ? name : name[..dot];
        return !string.IsNullOrWhiteSpace(root) && !root.Equals("Fields", StringComparison.OrdinalIgnoreCase)
            && !root.Equals("Parameters", StringComparison.OrdinalIgnoreCase)
            && !root.Equals("Totals", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>匹配后面紧跟点号的最长已声明表名，避免将表名内的点号当成关系路径。</summary>
    /// <typeparam name="T">运行表、字典定义或源名称。</typeparam>
    /// <param name="reference">不含外层方括号的完整字段引用。</param>
    /// <param name="sources">当前上下文实际可见的数据源。</param>
    /// <param name="getName">取得内部名的函数。</param>
    /// <returns>最长匹配项。无匹配或属于保留命名空间时返回空。</returns>
    public static T? FindSource<T>(string reference, IEnumerable<T> sources, Func<T, string> getName) where T : class
    {
        T? match = null;
        int longest = 0;
        foreach (var source in sources)
        {
            string name = getName(source);
            if (name.Length <= longest || reference.Length <= name.Length || reference[name.Length] != '.' ||
                !reference.StartsWith(name, StringComparison.OrdinalIgnoreCase) || !CanQualifySource(name)) continue;
            match = source;
            longest = name.Length;
        }
        return match;
    }
}
