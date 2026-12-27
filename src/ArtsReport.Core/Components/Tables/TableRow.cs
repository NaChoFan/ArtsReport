namespace ArtsReport.Core;

/// <summary>
/// 表示表格中的一行。
/// </summary>
public sealed class TableRow
{
    /// <summary>获取或设置原生行名称；为空时保留旧模板的匿名行行为。</summary>
    public string? Name { get; set; }

    /// <summary>
    /// 获取或设置行高，单位为毫米。
    /// </summary>
    public double Height { get; set; } = 8;

    /// <summary>获取或设置是否在分页前按已求值内容重新测量行高；允许增长和收缩，不改写设计高度。</summary>
    public bool AutoSize { get; set; }

    /// <summary>获取或设置运行行高下限，单位毫米；默认0。</summary>
    public double MinHeight { get; set; }

    /// <summary>获取或设置运行行高上限，单位毫米；null表示产品模型不限制，0表示明确的零高度上限。</summary>
    public double? MaxHeight { get; set; }

    /// <summary>获取或设置是否在本行之前换页；分页片段首行不额外生成空白页。</summary>
    public bool PageBreak { get; set; }

    /// <summary>获取或设置连续保留行数（包含本行）；0或1不成组，组内嵌套声明不扩大当前组。</summary>
    public int KeepRows { get; set; }

    /// <summary>
    /// 获取或设置单元格集合。
    /// </summary>
    public List<TableCell> Cells { get; set; } = [];

    /// <summary>获取或设置被合并跨度覆盖的物理格；与可见Cells分离，保留数据但不绘制或执行表达式。</summary>
    public List<TableCoveredCell> CoveredCells { get; set; } = [];
}
