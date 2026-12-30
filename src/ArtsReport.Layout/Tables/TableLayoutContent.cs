namespace ArtsReport.Layout;

/// <summary>
/// 表示表格组件布局内容。
/// </summary>
public sealed class TableLayoutContent
{
    /// <summary>原生自动矩阵或按字段展开的动态表，从列宽测量到冻结视觉行使用同一套字体留量。</summary>
    internal bool MeasureFittedCells { get; set; }

    /// <summary>本次准备是否实际按正文可用宽度等比缩窄了动态列。</summary>
    internal bool ColumnsShrunkToPage { get; set; }

    /// <summary>分页前自动矩阵的单行原型高度，单位毫米。零表示不使用设计端小数行距。</summary>
    internal double NativeSingleLineHeight { get; set; }

    /// <summary>有独立表头留白的排名外小计。仅在自动测量前用原文与预览文字的宽差抵扣行内按钮占位。</summary>
    internal (TableLayoutCell Cell, string Caption)? MatrixOtherHeader { get; set; }

    /// <summary>动态宽表在同页续排时两个横向面板的纵向间距，单位为毫米。</summary>
    internal double WrappedGap { get; set; }

    /// <summary>按列构建的动态表可把位于表格上方、与表格不重叠的标题放在首个横向片段。</summary>
    internal bool HasDynamicColumns { get; set; }
    /// <summary>获取或设置运行列宽是否已测量/冻结；零是实际宽度而非旧模板缺省权重，所有逻辑列必须提供有限非负宽度。</summary>
    public bool PreserveColumnWidths { get; set; }
    /// <summary>新启用的普通宽表按原生规则在跨列片段保留显示值；既有Matrix/直接切片默认仍仅保留原锚点，防止日期/时长等类型边界回退。</summary>
    internal bool RepeatTextAcrossHorizontalSpans { get; set; }
    /// <summary>Matrix运行列对应的角色限制，仅用于合并完成后的自动尺寸；分页后不再测量，不写回模板。</summary>
    internal List<ArtsReport.Core.MatrixColumnSize?> MatrixColumnSizes { get; set; } = [];

    /// <summary>由Matrix生成的统一布局，分页必须能容纳完整表头与最小明细块；普通表格保留原有原子块越界策略。</summary>
    internal bool IsMatrix { get; set; }

    /// <summary>
    /// 获取或设置按列顺序排列的设计宽度，单位为毫米；空集合表示自动均分。
    /// </summary>
    public List<double> ColumnWidths { get; set; } = [];

    /// <summary>获取或设置与逻辑列对应的有效分页声明；空集合表示无指令，已切片面板不再次执行源指令。</summary>
    public List<TableLayoutColumn> ColumnPagination { get; set; } = [];

    /// <summary>获取或设置普通表是否允许在行边界裁剪RowSpan并接续文字；由Core合并格意图生成，与自动纵向分页VerticalPagination独立。</summary>
    public bool SplitRowSpans { get; set; }

    /// <summary>获取或设置是否按页高自动切行；关闭时仍执行行PageBreak。默认true维持既有Table/Matrix布局行为。</summary>
    public bool VerticalPagination { get; set; } = true;

    /// <summary>
    /// 获取或设置表格行集合。
    /// </summary>
    public List<TableLayoutRow> Rows { get; set; } = [];

    /// <summary>
    /// 获取或设置是否跨页重复表头。
    /// </summary>
    public bool RepeatHeader { get; set; }

    /// <summary>获取或设置跨页重复的起始表头行数；默认1兼容普通表格，Matrix按列维度层数设置。实际使用时限制到现有行数。</summary>
    public int HeaderRowCount { get; set; } = 1;

    /// <summary>获取或设置横向切片时重复的起始行标题列数，Matrix使用行维度层数。</summary>
    public int HeaderColumnCount { get; set; }

    /// <summary>获取或设置是否启用完整列横向分页；仅统一布局处理，导出端不得独立切片。</summary>
    public bool HorizontalPagination { get; set; }

    /// <summary>获取或设置宽表的二维分页顺序。矩阵默认先下后右，原生图片矩阵按同行横向展开后再换行。</summary>
    public ArtsReport.Core.ReportTablePageOrder HorizontalPageOrder { get; set; } = ArtsReport.Core.ReportTablePageOrder.DownThenAcross;

    /// <summary>判断零起始行号是否属于起始表头块；负数和超出现有行数的配置不会产生额外表头行。</summary>
    public bool IsHeaderRow(int rowIndex) => rowIndex >= 0 && rowIndex < Math.Clamp(HeaderRowCount, 0, Rows.Count);

    /// <summary>
    /// 按调用方总宽度解析逻辑列；旧模板缺失列沿用平均权重，已测量列保留明确零宽度。
    /// </summary>
    /// <param name="totalWidth">表格最终宽度，单位由调用方决定。</param>
    /// <returns>与逻辑列顺序一致的宽度；通常总和等于指定宽度，已解析的全零网格保持全零而不造出可见列。</returns>
    public IReadOnlyList<double> ResolveColumnWidths(double totalWidth)
    {
        int rowColumnCount = GetLogicalColumnCount();
        int columnCount = Math.Max(ColumnWidths.Count, rowColumnCount);
        if (columnCount == 0) return [];

        if (PreserveColumnWidths)
        {
            double total = ColumnWidths.Sum();
            if (ColumnWidths.Count != columnCount || ColumnWidths.Any(width => !double.IsFinite(width) || width < 0)
                || !double.IsFinite(total) || !double.IsFinite(totalWidth) || totalWidth < 0)
                throw new ReportLayoutException("运行列宽必须完整、非负且有限，不能以缺省均分覆盖测量结果。");
            return ColumnWidths.Select(width => total > 0 ? width / total * totalWidth : 0).ToArray();
        }

        double normalizedTotal = double.IsFinite(totalWidth) && totalWidth > 0 ? totalWidth : columnCount;
        double fallback = ColumnWidths.Where(width => double.IsFinite(width) && width > 0).DefaultIfEmpty(1).Average();
        double[] weights = Enumerable.Range(0, columnCount)
            .Select(index => index < ColumnWidths.Count && double.IsFinite(ColumnWidths[index]) && ColumnWidths[index] > 0 ? ColumnWidths[index] : fallback)
            .ToArray();
        double scale = normalizedTotal / weights.Sum();
        return weights.Select(width => width * scale).ToArray();
    }

    /// <summary>计算考虑跨行占位后的逻辑列数，避免 RowSpan 使后续行错位。</summary>
    private int GetLogicalColumnCount()
    {
        HashSet<(int Row, int Column)> occupied = [];
        int maximum = 0;
        for (int rowIndex = 0; rowIndex < Rows.Count; rowIndex++)
        {
            int columnIndex = 0;
            foreach (TableLayoutCell cell in Rows[rowIndex].Cells)
            {
                while (occupied.Contains((rowIndex, columnIndex))) columnIndex++;
                int columnSpan = Math.Max(1, cell.ColumnSpan);
                int rowSpan = Math.Max(1, cell.RowSpan);
                for (int rowOffset = 0; rowOffset < rowSpan; rowOffset++)
                {
                    for (int columnOffset = 0; columnOffset < columnSpan; columnOffset++)
                    {
                        occupied.Add((rowIndex + rowOffset, columnIndex + columnOffset));
                    }
                }
                columnIndex += columnSpan;
                maximum = Math.Max(maximum, columnIndex);
            }
        }
        return maximum;
    }
}
