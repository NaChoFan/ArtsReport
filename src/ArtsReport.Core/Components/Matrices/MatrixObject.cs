namespace ArtsReport.Core;

/// <summary>
/// 表示按行维度和列维度汇总数据的 Matrix 交叉表组件。
/// </summary>
public sealed class MatrixObject : ReportComponent
{
    /// <summary>获取或设置高级矩阵特有的并列分组、阶梯标题、交互、折行与图形显示。空值沿用标准交叉表。</summary>
    public MatrixAdvancedOptions? Advanced { get; set; }

    /// <summary>获取或设置运行时按最终单元格文字自动调整全部行列尺寸；默认false保留旧模板几何。列宽受现有角色Min/Max限制，分页不重新测量。</summary>
    public bool AutoSize { get; set; }

    /// <summary>获取或设置数据源名称。为空时使用第一个运行时数据表；明确名称未找到时输出诊断，不替换为其他表。</summary>
    public string? DataSourceName { get; set; }

    /// <summary>获取或设置聚合前的逐记录过滤表达式；为空包含全部记录，非空需求值为bool，false记录不生成维度或参与任何总计。</summary>
    public string? FilterExpression { get; set; }

    /// <summary>获取或设置行维度表达式。</summary>
    public string? RowExpression { get; set; }

    /// <summary>获取或设置列维度表达式。</summary>
    public string? ColumnExpression { get; set; }

    /// <summary>
    /// 获取或设置多级行维度。忽略空表达式后有有效维度时优先于兼容属性 RowExpression，否则回退该属性。
    /// </summary>
    public List<MatrixDimensionDefinition> RowDimensions { get; set; } = [];

    /// <summary>获取或设置是否纵向合并同一父路径的连续行标题；默认模式小计/总计中断，UseNativeRowHeaders模式包含所属内层汇总。叶级不合并，默认false保留历史布局。</summary>
    public bool MergeRowHeaders { get; set; }

    /// <summary>获取或设置原生Matrix行标题树布局：内层汇总标题位于父路径右侧并横向覆盖剩余标题列，父跨度包含所属汇总；MergeRowHeaders=false对应拆分重复父标题。默认false不改变既有产品模板。</summary>
    public bool UseNativeRowHeaders { get; set; }

    /// <summary>获取或设置原生Matrix列标题树布局：父标题包含所属内层汇总列，汇总标题纵跨剩余表头层；默认false保留产品历史小计标题。</summary>
    public bool UseNativeColumnHeaders { get; set; }

    /// <summary>获取或设置按原生二维模板恢复角区文字、表达式及跨度；跨度截断到角区边界，覆盖格保留于模板但不重复显示。默认false保持历史维度标题布局。</summary>
    public bool UseNativeCorner { get; set; }

    /// <summary>
    /// 获取或设置多级列维度。忽略空表达式后有有效维度时优先于兼容属性 ColumnExpression，否则回退该属性。
    /// </summary>
    public List<MatrixDimensionDefinition> ColumnDimensions { get; set; } = [];

    /// <summary>获取或设置参与聚合的数值表达式；Count 聚合时允许为空。</summary>
    public string? ValueExpression { get; set; }

    /// <summary>获取或设置单元格聚合方式。</summary>
    public MatrixAggregateKind AggregateKind { get; set; } = MatrixAggregateKind.Sum;

    /// <summary>获取或设置指标。为空沿用单指标属性，非空时按集合顺序输出，第一项用于按合计排序。</summary>
    public List<MatrixMeasureDefinition> RowMeasures { get; set; } = [];

    /// <summary>获取或设置是否在每个数据列下横排各项指标，并在重复表头中显示各自的名称。默认每组指标纵向排列。</summary>
    public bool MeasuresSideBySide { get; set; }

    /// <summary>获取或设置纵排指标标题列的表头文字。仅配置了多指标且按行显示时使用。</summary>
    public string MeasureHeaderText { get; set; } = "指标";

    /// <summary>获取或设置纵排指标名称列的毫米尺寸。为空时继承相邻行标题的列宽和自动调整策略。</summary>
    public MatrixColumnSize? MeasureHeaderSize { get; set; }

    /// <summary>获取或设置横跨数值区的静态矩阵标题。空值或空白文字不占用额外的重复表头行。</summary>
    public string? Title { get; set; }

    /// <summary>获取或设置两层行维度是否在同一标题列中先显示父组合计，再逐行显示子项。依赖行小计，默认关闭。</summary>
    public bool SteppedRows { get; set; }

    /// <summary>获取或设置阶梯行子标题是否将 1 到 12 的月份数字显示为当前区域的月份名称。分组和排序仍使用原始值。</summary>
    public bool ShowChildMonthNames { get; set; }

    /// <summary>获取或设置单层列维度的附加比较列。使用每行实际聚合结果计算，含总计行，不重复读取明细。</summary>
    public List<MatrixColumnComparison> ColumnComparisons { get; set; } = [];

    /// <summary>获取或设置聚合值的.NET数值显示格式，如0.00、N2或0.0%；为空时沿用0.##，不改变原始聚合值。</summary>
    public string? ValueFormat { get; set; }

    /// <summary>获取或设置Excel自定义数字格式，如#,##0.00或0.0%；非空时XLSX保留原始数值而非解析显示文字。它与.NET显示格式独立，不自动转换标准格式码。</summary>
    public string? ExcelNumberFormat { get; set; }

    /// <summary>获取或设置每个行维度标题列的最小宽度，单位毫米；零沿用设计总宽度均分，不限制实际文字宽度。</summary>
    public double RowHeaderMinWidth { get; set; }

    /// <summary>获取或设置每个动态数值列（含小计/总计）的最小宽度，单位毫米；零沿用设计宽度均分，设置后运行时总宽可增长。</summary>
    public double DataColumnMinWidth { get; set; }

    /// <summary>获取或设置按标题、明细、小计和总计角色重复的列尺寸与自动覆盖；为空保持历史均分/两类最小宽规则，自动模式按内容测量。</summary>
    public MatrixColumnSizeTemplate? ColumnSizes { get; set; }

    /// <summary>获取或设置动态单元格的角色外观及手工行高；为空保持原样式，条件样式在模板外观之后覆盖。</summary>
    public MatrixAppearanceTemplate? Appearance { get; set; }

    /// <summary>获取或设置超出纸面时按完整数值列横向分页，并在各片重复行标题；默认关闭保留历史行为。</summary>
    public bool HorizontalPagination { get; set; }

    /// <summary>获取或设置是否输出每个行维度的合计列。</summary>
    public bool ShowRowTotals { get; set; } = true;

    /// <summary>获取或设置是否输出每个列维度的合计行。</summary>
    public bool ShowColumnTotals { get; set; } = true;

    /// <summary>获取或设置多级行维度变化时是否输出父级小计行。</summary>
    public bool ShowSubtotals { get; set; }

    /// <summary>获取或设置父级小计标题后缀。</summary>
    public string SubtotalText { get; set; } = "小计";

    /// <summary>获取或设置多级列维度变化时是否输出父级小计列。</summary>
    public bool ShowColumnSubtotals { get; set; }

    /// <summary>获取或设置列维度父级小计标题后缀。</summary>
    public string ColumnSubtotalText { get; set; } = "小计";
    /// <summary>获取或设置左上角维度标题。</summary>
    public string CornerText { get; set; } = "项目";

    /// <summary>获取或设置空维度值的显示文本。</summary>
    public string NullDimensionText { get; set; } = "(空)";

    /// <summary>获取或设置没有聚合结果的单元格显示文本。</summary>
    public string EmptyCellText { get; set; } = string.Empty;

    /// <summary>获取或设置合计标题。</summary>
    public string TotalText { get; set; } = "合计";

    /// <summary>获取按聚合值依次应用的条件单元格样式规则。</summary>
    public List<MatrixCellStyleRule> CellStyleRules { get; set; } = [];

    /// <summary>获取或设置是否只显示数值区和列标题。隐藏时仍按实际行维度分组，供并列矩阵共用同一份行标题。</summary>
    public bool HideRowHeaders { get; set; }

    /// <summary>获取或设置同带前一个矩阵展开后是否保持原设计水平间距。只作用于顶层同高度矩阵。</summary>
    public bool FollowPreviousMatrix { get; set; }

    /// <summary>获取明细交叉格内按聚合值逐级显示的矩形标记，以最后一个满足门槛的标记决定全部可见标记的颜色。</summary>
    public List<MatrixIndicatorMark> Indicators { get; set; } = [];

    /// <summary>获取或设置单层行标题的明细链接。传入当前行分组原值。</summary>
    public ReportHyperlink? RowHeaderLink { get; set; }

    /// <summary>获取或设置单层列标题的明细链接。传入当前列分组原值。</summary>
    public ReportHyperlink? ColumnHeaderLink { get; set; }

    /// <summary>获取或设置单层交叉格的明细链接。按列、行顺序传给目标参数的两个子参数。</summary>
    public ReportHyperlink? DetailCellLink { get; set; }

    /// <summary>获取或设置带明细链接的矩阵单元格在预览悬停时使用的实色或玻璃高光，不改变打印颜色。</summary>
    public string? HoverBackground { get; set; }
}
