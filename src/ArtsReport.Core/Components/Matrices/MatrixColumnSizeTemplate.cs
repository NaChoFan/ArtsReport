namespace ArtsReport.Core;

/// <summary>按Matrix角色保存手工列尺寸；明细和小计按动态组重复，不能按输出列序号套用源模板列。</summary>
public sealed class MatrixColumnSizeTemplate
{
    /// <summary>获取或设置每个行维度标题列的尺寸，按从外层到内层顺序。</summary>
    public List<MatrixColumnSize> RowHeaders { get; set; } = [];
    /// <summary>获取或设置每个动态明细列的尺寸。</summary>
    public MatrixColumnSize Detail { get; set; } = new();
    /// <summary>获取或设置各父级小计列尺寸，索引为父级维度层号，从零开始。</summary>
    public List<MatrixColumnSize> Subtotals { get; set; } = [];
    /// <summary>获取或设置行总计列尺寸；为空时使用基础列宽规则。</summary>
    public MatrixColumnSize? Total { get; set; }
}
