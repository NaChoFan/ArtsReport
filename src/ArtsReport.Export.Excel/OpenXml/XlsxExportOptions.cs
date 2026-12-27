namespace ArtsReport.Export.Excel;

/// <summary>表示单次 XLSX 导出的策略，通过 RenderContext.FormatOptions 由宿主显式传入。</summary>
public sealed class XlsxExportOptions
{
    /// <summary>获取工作簿统一页签颜色；null保持Excel默认颜色。支持可带一个#前缀的6位RGB或8位ARGB十六进制，忽略首尾空白；其他文本在写出前拒绝。</summary>
    public string? TabColor { get; init; }

    /// <summary>获取按一基输出工作表序号配置的页签颜色；未命中表沿用TabColor，命中null显式恢复默认。序号必须指向本次输出表，颜色格式与TabColor相同；集合在写出前验证并捕获。</summary>
    public IReadOnlyDictionary<int, string?>? WorksheetTabColors { get; init; }

    /// <summary>
    /// 获取按一基输出工作表序号配置的冻结策略；null 或空集合沿用工作簿统一策略。
    /// 命中的条目完整替换该表的两轴冻结策略，条目内行数null恢复自动表头、列数null不冻结列。
    /// 序号必须指向本次实际工作表（空文档兜底表为1），不得使用模板页名或逻辑页码；无效序号、空条目及非法计数在写出前拒绝。
    /// </summary>
    public IReadOnlyDictionary<int, XlsxFreezePaneOptions>? WorksheetFreezePanes { get; init; }

    /// <summary>
    /// 获取每个工作表冻结的顶部原生行数；null 沿用顶部逻辑表头自动识别，0 显式关闭行冻结。
    /// 范围为 0 至 1048575，以保留至少一行可滚动区域；计数包括布局网格切分出的空白行，不是报表逻辑行数。
    /// </summary>
    public int? FrozenRowCount { get; init; }

    /// <summary>
    /// 获取每个工作表冻结的左侧原生列数；null 或 0 不冻结列，与行冻结独立。
    /// 范围为 0 至 16383，以保留至少一列可滚动区域；超过当前已用区域的有效计数仍按原值输出。
    /// </summary>
    public int? FrozenColumnCount { get; init; }

    /// <summary>获取是否将RTF改为可编辑DrawingML文本框，以保留字符底色及逐段样式；不输出对应原生单元格值。默认false保持单元格数据模式。</summary>
    public bool RichTextAsDrawing { get; init; }

    /// <summary>获取显式四边留白策略；默认拒绝，DrawingOverlay明确选择保留底层数据及显示快照的双层输出。</summary>
    public XlsxCellPaddingMode CellPaddingMode { get; init; }

    /// <summary>
    /// 获取是否将一个布局页面缩放到一张打印纸；默认 false，按100%保留布局物理尺寸。
    /// 布局已包含页面留白，导出不再额外叠加 Excel 页边距或水平居中。
    /// </summary>
    public bool FitToPage { get; init; }

    /// <summary>
    /// 获取是否把以等号开头的普通单元格文本写为 Excel 公式；默认 false，保留业务原文。
    /// 仅在宿主信任模板及所有数据来源时开启；本选项不是公式沙箱，不限制外部引用或函数。
    /// </summary>
    public bool AllowFormulas { get; init; }
}
