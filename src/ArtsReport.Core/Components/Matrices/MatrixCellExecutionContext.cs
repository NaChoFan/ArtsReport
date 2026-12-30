namespace ArtsReport.Core;

/// <summary>交叉表正文条件求值的只读位置快照，索引从零开始并包含小计/总计，不含标题列/表头。</summary>
public sealed class MatrixCellExecutionContext
{
    /// <summary>获取或初始化当前交叉表名称。</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>获取或初始化当前正文行序号。</summary>
    public int RowIndex { get; init; }
    /// <summary>获取或初始化当前正文列序号。</summary>
    public int ColumnIndex { get; init; }
    /// <summary>获取或初始化未格式化的实际聚合值，无记录结果为空。</summary>
    public double? AggregateValue { get; init; }

    /// <summary>获取当前行分组原值，按外层到内层排列。小计只包含所属父级，总计为空。</summary>
    public IReadOnlyList<object?> RowValues { get; init; } = [];

    /// <summary>获取当前列分组原值，按外层到内层排列。小计只包含所属父级，总计为空。</summary>
    public IReadOnlyList<object?> ColumnValues { get; init; } = [];
}
