namespace ArtsReport.Core;

/// <summary>
/// 表示数据带的一项排序规则；集合顺序即排序优先级。
/// </summary>
public sealed class ReportSortDefinition
{
    /// <summary>
    /// 获取或设置排序字段表达式，例如 Name 或 [Fields.Name]。
    /// </summary>
    public string Expression { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置排序方向；为 None 时忽略本项。
    /// </summary>
    public ReportSortDirection Direction { get; set; } = ReportSortDirection.Ascending;
}
