namespace ArtsReport.Data.Greenplum;

/// <summary>声明一条查询条件。只保存列名、比较类型和宿主参数的引用，不保存值。</summary>
/// <param name="Column">宿主允许的列名，大小写必须完全匹配。</param>
/// <param name="Comparison">限定的比较操作。</param>
/// <param name="ParameterName">显式宿主参数的完整名称，使用点分隔嵌套层级。判空时必须省略。</param>
public sealed record GreenplumFilter(string Column, GreenplumComparison Comparison, string? ParameterName = null);
