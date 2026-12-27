namespace ArtsReport.Core;

/// <summary>
/// 指定数据带字段的排序方向。
/// </summary>
public enum ReportSortDirection
{
    /// <summary>不改变数据源原始顺序。</summary>
    None,

    /// <summary>按字段值升序排列，空值排在最前。</summary>
    Ascending,

    /// <summary>按字段值降序排列，空值排在最后。</summary>
    Descending,
}
