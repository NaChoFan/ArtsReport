namespace ArtsReport.Core;

/// <summary>定义高级矩阵在每一个行分组下分别输出的指标及独立数字格式。</summary>
public sealed class MatrixMeasureDefinition
{
    /// <summary>获取或设置行内指标标题。标题必须非空，同一矩阵中的各指标使用不同标题。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>获取或设置当前指标的逐记录输入表达式。Count 按通过过滤的记录数计数，允许省略。</summary>
    public string? ValueExpression { get; set; }

    /// <summary>获取或设置指标在明细、小计和总计交叉位置使用的聚合类型。</summary>
    public MatrixAggregateKind AggregateKind { get; set; } = MatrixAggregateKind.Sum;

    /// <summary>获取或设置该指标的数值显示格式，空值时沿用矩阵默认格式。</summary>
    public ReportNumberFormat? NumberFormat { get; set; }
}
