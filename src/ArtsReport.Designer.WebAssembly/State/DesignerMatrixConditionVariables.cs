using System.Text.RegularExpressions;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>设计期矩阵正文变量目录；供候选、受限样例占位和成员引用诊断共用，不替代正式运行求值。</summary>
internal static class DesignerMatrixConditionVariables
{
    /// <summary>只读成员与中文说明，不持有任何实际聚合值。</summary>
    internal static IReadOnlyList<(string Name, string Description)> Members { get; } = Array.AsReadOnly(new[]
    {
        ("AggregateValue", "未格式化聚合值，可为null"), ("RowIndex", "从0起的正文行号，含小计总计"),
        ("ColumnIndex", "从0起的正文列号，含小计总计"),
    });

    /// <summary>只限定设计期试算可可靠占位的名称子集，不更改正式引擎命名能力。</summary>
    internal static bool IsSampleName(string name) => name.Length is > 0 and <= 128 &&
        Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>按正式成员的忽略大小写政策核对目录，不反射模板或宿主对象。</summary>
    internal static bool IsMember(string name) => Members.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
