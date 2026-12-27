namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 指定 Matrix 交叉表在设计画布中可直接编辑的语义区域。
/// </summary>
public enum MatrixInlineEditTarget
{
    /// <summary>左上角维度标题。</summary>
    Corner,

    /// <summary>首个行维度表达式。</summary>
    RowDimension,

    /// <summary>首个列维度表达式。</summary>
    ColumnDimension,

    /// <summary>聚合数值表达式。</summary>
    Value,

    /// <summary>合计标题。</summary>
    Total,
}
