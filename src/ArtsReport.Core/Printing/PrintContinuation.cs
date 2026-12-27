namespace ArtsReport.Core;

/// <summary>本次断打的明细范围和纸上定位。参数仅用于当前作业，不随模板、数据源或下次打印保存。</summary>
public sealed record PrintContinuation
{
    /// <summary>按筛选、排序后的顺序跳过的主记录数。若输入仅含新增记录，保留零。</summary>
    public int SkipRows { get; init; }

    /// <summary>起印的纸面行号，从一开始。为空时直接按距纸顶的毫米位置起印。</summary>
    public int? StartRow { get; init; }

    /// <summary>从纸张顶边到第一行的距离（毫米）。按位置起印时即为起印位置，已含上边距。</summary>
    public double TopMillimeters { get; init; }

    /// <summary>按行定位时纸面相邻行的间距（毫米），仅用于定位，不改变模板高度。</summary>
    public double RowHeightMillimeters { get; init; }

    /// <summary>校验本次输入并计算首张纸距纸顶的起印位置（毫米）。</summary>
    public double GetStartMillimeters()
    {
        if (SkipRows < 0) throw new ArgumentOutOfRangeException(nameof(SkipRows), "已印记录数不能为负数。");
        if (!double.IsFinite(TopMillimeters) || TopMillimeters < 0)
            throw new ArgumentOutOfRangeException(nameof(TopMillimeters), "距纸顶的距离必须为非负有限值。");
        if (StartRow is not int row) return TopMillimeters;
        if (row < 1) throw new ArgumentOutOfRangeException(nameof(StartRow), "纸面行号从 1 开始。");
        if (!double.IsFinite(RowHeightMillimeters) || RowHeightMillimeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(RowHeightMillimeters), "纸面行距必须为正的有限值。");
        double start = TopMillimeters + (row - 1) * RowHeightMillimeters;
        if (!double.IsFinite(start)) throw new ArgumentOutOfRangeException(nameof(StartRow), "起印位置超出有效范围。");
        return start;
    }
}
