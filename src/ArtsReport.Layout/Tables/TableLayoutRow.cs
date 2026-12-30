namespace ArtsReport.Layout;

/// <summary>
/// 表示布局结果中的表格行。
/// </summary>
public sealed class TableLayoutRow
{
    /// <summary>Matrix源角色尺寸策略；仅在分页前计算，源定义只读，分页副本不重新测量。</summary>
    internal ArtsReport.Core.MatrixRowAppearance? MatrixAppearance { get; set; }
    /// <summary>原生Matrix内层汇总所归属的父路径层级；用于生成动态标题列跨度，不写回模板。</summary>
    internal int? MatrixSubtotalLevel { get; set; }
    /// <summary>Matrix明细完整路径或原生内层汇总所属父路径；普通小计/总计为空，不进入导出或模板。</summary>
    internal IReadOnlyList<string>? MatrixRowHeaderPath { get; set; }
    /// <summary>当前分组的原始行维度值，仅供交叉表条件与明细跳转在分页前读取。</summary>
    internal IReadOnlyList<object?> MatrixDimensionValues { get; set; } = [];
    /// <summary>
    /// 获取或设置行高，单位为毫米。
    /// </summary>
    public double Height
    {
        get => SharedHeight?.Value ?? _height;
        set { if (SharedHeight is { } shared) shared.Value = value; else _height = value; }
    }

    private double _height;
    /// <summary>仅规划期的宽表面板共享行高，续页文字补差在所有面板生效；物化片段不携带此引用。</summary>
    internal TableRowHeight? SharedHeight { get; set; }
    /// <summary>源行运行高度上限，供分页补差遵守约束；null不限，物化片段不再增长。</summary>
    internal double? MaximumHeight { get; set; }

    /// <summary>获取或设置源行的前置换页声明；片段首行忽略此标志。</summary>
    public bool PageBreak { get; set; }

    /// <summary>获取或设置包含本行的有效原子组行数；布局前已消除组内嵌套声明，不回写源模板。</summary>
    public int KeepRows { get; set; }

    /// <summary>
    /// 获取或设置单元格集合。
    /// </summary>
    public List<TableLayoutCell> Cells { get; set; } = [];

    /// <summary>物化分页行的唯一完整快照入口；保留格来源但解除规划期行高、留白和边框共享。</summary>
    internal TableLayoutRow CloneForPagination(CancellationToken cancellationToken)
    {
        TableLayoutRow result = new() { Height = Height, MaximumHeight = MaximumHeight, PageBreak = PageBreak, KeepRows = KeepRows,
            MatrixAppearance = MatrixAppearance, MatrixSubtotalLevel = MatrixSubtotalLevel, MatrixRowHeaderPath = MatrixRowHeaderPath };
        foreach (var cell in Cells) { cancellationToken.ThrowIfCancellationRequested(); result.Cells.Add(cell.CloneForPagination()); }
        return result;
    }
}

/// <summary>普通宽表规划期共享的可增长行高；只修改布局快照，不引用或回写Core行。</summary>
internal sealed class TableRowHeight
{
    internal double Value { get; set; }
}
