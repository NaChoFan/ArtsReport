namespace ArtsReport.Core;

/// <summary>
/// 指定 Matrix 条件单元格样式应用到明细、合计或全部数值单元格。
/// </summary>
public enum MatrixCellStyleTarget
{
    /// <summary>仅应用到普通交叉明细单元格。</summary>
    Detail,
    /// <summary>仅应用到行合计、列合计和父级小计单元格。</summary>
    Totals,
    /// <summary>应用到全部数值单元格。</summary>
    All,
}
