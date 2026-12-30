using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示报表布局选项。
/// </summary>
public sealed class ReportLayoutOptions
{
    /// <summary>可选的宿主条码编码器。接收已解析的实际值，只返回内嵌 PNG，空值使用布局层编码器。</summary>
    public Func<BarcodeObject, string, string?>? EncodeBarcodeImage { get; init; }

    /// <summary>当前预览会话的高级矩阵排序、折叠及允许触发的命令。布局不写模板，正常打印不设置该属性。</summary>
    internal MatrixPreviewState? MatrixPreview { get; set; }

    /// <summary>仅本次作业的断打选择。为空时执行普通整单布局。</summary>
    public PrintContinuation? Continuation { get; set; }

    /// <summary>本次布局最多生成的物理页数；空值不限制，非空必须大于零。只限制分页，不限制数据读取、排序、汇总或单个组件的预计算。</summary>
    public int? PageLimit { get; set; }

    /// <summary>是否因总页数表达式自动追加分页，默认开启。关闭时只执行模板声明的遍数，双遍模板仍在首遍统计总页数。</summary>
    public bool AutoCalculateTotalPages { get; set; } = true;

    /// <summary>获取或设置是否按旧桌面宿主的段落终止、字体测量和外框裁切方式准备普通文本。提供真实字体指标时预排未旋转文字，表格和分格文本沿用各自规则。</summary>
    public bool UseLegacyTextLayout { get; set; }

    /// <summary>是否在分页前使用真实字体指标固定自动增高段落的折行和默认行距。设计器启用，普通 SDK 默认沿用自身行高和换行规则。</summary>
    public bool PremeasureParagraphs { get; set; }

    /// <summary>空白版式预览是否保留空文本框的设计高度，避免占位空行触发收缩并上移后续组件。默认按实际内容排版。</summary>
    public bool PreserveEmptyTextHeight { get; set; }

    /// <summary>获取或设置真实字体整行测量策略；空值沿用平台无关估算。仅参与布局，不保存到模板或改变表达式求值。</summary>
    public IReportTextMeasurer? TextMeasurer { get; set; }

    /// <summary>当前布局调用的内部取消作用域；由引擎临时设置并在finally恢复，不作为模板或公开配置保存。</summary>
    internal CancellationToken RuntimeCancellationToken { get; set; }

    /// <summary>当前内联子报表深度，主报表为零。进入内部页时递增，退出时恢复，防止重新规划时丢失递归保护。</summary>
    internal int SubreportDepth { get; set; }

    /// <summary>当前正在布局的报表及页面正文宽度（毫米），用于解析动态表格的字典、关系及缩宽规则，完成时恢复上层作用域。</summary>
    internal (ReportDocument? Report, double Width) TableContext { get; set; }

    /// <summary>当前准备批次的预览名和各联打印名，仅在布局期间使用，不向输入数据或业务参数写值。</summary>
    internal string[]? CopyNames { get; set; }

    /// <summary>
    /// 获取或设置报表运行上下文。
    /// </summary>
    public ReportExecutionContext ExecutionContext { get; set; } = new();

    /// <summary>
    /// 获取或设置表达式求值函数。为空时表达式按原文输出。
    /// </summary>
    public Func<string, ReportExecutionContext, object?>? EvaluateExpression { get; set; }

    /// <summary>
    /// 获取或设置本次准备的组件显示值提供器。普通文本可返回最终字符串，复选框可返回布尔值，
    /// 空图片框可返回已校验的内嵌位图数据地址，空串表示本行隐藏图片。
    /// 空引用沿用原绑定。只消费当前组件的值，不会把返回文本再次当作表达式，也不将委托写入模板。
    /// </summary>
    public Func<ReportComponent, ReportExecutionContext, object?>? ResolveDisplayValue { get; set; }

    /// <summary>本次准备的逐行文字前景色和装饰线显隐。空值沿用原属性，不能变更文字内容、图片来源或打印和导出权限。</summary>
    public Func<ReportComponent, ReportExecutionContext, (string? Foreground, bool? LineVisible)>? ResolveRowAppearance { get; set; }
    /// <summary>获取或设置当前行的文字方向读取器。仅使用已验证的数据列绑定，未匹配的文字沿用正常方向。</summary>
    public Func<ReportComponent, ReportExecutionContext, bool>? ResolveRightToLeft { get; set; }

    /// <summary>获取或设置按逻辑页码选择页眉及页脚子带的规则。未绑定的子带沿用模板初始可见性。</summary>
    public IReadOnlyDictionary<ReportBand, Func<int, bool>>? PageChildVisibility { get; set; }

    /// <summary>获取或设置数据带每隔多少条实际记录强制换页，按已排序筛选的记录计数，自然分页不重置计数。</summary>
    public IReadOnlyDictionary<ReportBand, int>? RecordBreakIntervals { get; set; }

    /// <summary>可选的组件失败观察入口，仅在组件布局抛错时通知，随后原异常继续传播；嵌套组件先通知，外层容器后通知。</summary>
    /// <remarks>默认不启用，不存入模板；取消及致命异常不通知。回调应不抛错，否则回调自身异常按普通调用规则传播。调用方不得记录业务行/敏感正文。</remarks>
    public Action<ReportComponent, Exception>? ComponentFailure { get; set; }

    /// <summary>可选的组件自身条件求值失败观察器，提供实际组件、零基规则物理序号与原异常。</summary>
    /// <remarks>默认关闭，先于ComponentFailure；只观察原求值及bool结果校验，不用于Table单元格、Matrix角色或其他样式校验。空规则保留序号，取消/致命异常不通知；回调应不抛错且不得直接记录敏感异常正文。</remarks>
    public Action<ReportComponent, int, Exception>? ComponentConditionFailure { get; set; }

    /// <summary>可选的普通Table物理单元格失败观察入口，提供实际表和单元格引用后继续传播原异常。</summary>
    /// <remarks>默认关闭，先于外层组件失败通知；不包含行值，不用于Matrix角区或分页后的克隆单元格。取消/致命异常不通知，回调应不抛错。</remarks>
    public Action<TableObject, TableCell, Exception>? TableCellFailure { get; set; }

    /// <summary>可选的普通Table条件求值失败观察器，提供实际表/源格、零基规则物理序号及原异常。</summary>
    /// <remarks>默认关闭，先于TableCellFailure；仅观察条件原单次求值及bool结果校验，不含业务行，不用于Matrix角区或角色。空规则保留序号，取消/致命异常不通知；回调应不抛错且不得直接记录敏感异常正文。</remarks>
    public Action<TableObject, TableCell, int, Exception>? TableCellConditionFailure { get; set; }

    /// <summary>可选的普通Table正文片段失败观察器，携实际表/源单元格、零基片段序号及UTF-16起点、原异常。</summary>
    /// <remarks>默认关闭，先于TableCellFailure通知；不含业务行，不用于Matrix角区。显式Expression、禁用表达式、取消/致命异常不通知；回调应不抛错，不直接记录敏感异常正文。</remarks>
    public Action<TableObject, TableCell, (int Ordinal, int Character), Exception>? TableCellExpressionFailure { get; set; }

    /// <summary>可选的Text正文内嵌片段失败观察器，参数依次为实际求值Text、零基片段序号、零基UTF-16起始字符及原异常。</summary>
    /// <remarks>默认关闭，不通知显式Expression或禁用表达式；Text可能是普通表等内部临时对象，调用方须验证归属。取消/致命异常不通知，回调应不抛错且不直接记录敏感异常正文。</remarks>
    public Action<TextObject, int, int, Exception>? TextExpressionFailure { get; set; }

    /// <summary>可选的Matrix表达式失败观察器，提供实际组件、模板属性或原生角区源格路径与原异常；随后原异常继续传播。</summary>
    /// <remarks>默认关闭；覆盖过滤、行列维度、聚合输入、原生角区格物化及正文角色条件求值，不指向动态结果单元格或业务行。路径保留源集合一基物理下标；共享角色源格不猜唯一路径，角区/高亮不冒充普通TableCell通知。取消/致命异常不通知，回调应不抛错且不直接记录敏感异常正文。</remarks>
    public Action<MatrixObject, string, Exception>? MatrixExpressionFailure { get; set; }

    /// <summary>可选的原生Matrix角区正文片段失败观察器，提供实际矩阵、源格路径、零基片段序号/UTF-16起点及原异常。</summary>
    /// <remarks>默认关闭，先于MatrixExpressionFailure；不用于显式Expression或禁用正文，不冒充普通Table源格、业务行或显示选区。取消/致命异常不通知，回调应不抛错且不得直接记录敏感异常正文。</remarks>
    public Action<MatrixObject, string, (int Ordinal, int Character), Exception>? MatrixCornerExpressionFailure { get; set; }

    /// <summary>可选的图表分类/值表达式失败观察器，提供实际图表、模板属性路径与原异常，随后继续传播原异常。</summary>
    /// <remarks>默认关闭；有效系列路径保留一基物理下标，兼容单系列使用图表属性名。不代表数据点或业务行号；取消/致命异常不通知，回调应不抛错且不得直接记录敏感异常正文。</remarks>
    public Action<ChartObject, string, Exception>? ChartExpressionFailure { get; set; }

    /// <summary>可选的富文本Content内嵌表达式失败观察器，提供实际组件、零基片段序号/源UTF-16起点和原异常。</summary>
    /// <remarks>默认关闭；HTML/纯文本沿用正文解析，RTF沿用原正则匹配政策。不是解码或渲染后的字符位置，不通知显式Expression、取消或致命异常；回调应不抛错且不直接记录敏感异常正文。</remarks>
    public Action<RichTextObject, (int Ordinal, int Character), Exception>? RichTextExpressionFailure { get; set; }

    /// <summary>
    /// 获取或设置子报表解析函数。未指定时引擎仅解析文档内部的目标页面，无法解析时输出模板引用诊断。
    /// </summary>
    public Func<SubreportObject, ReportDocument?>? ResolveSubreport { get; set; }

    /// <summary>获取由当前报表定义的可复用样式集合。</summary>
    public IReadOnlyList<ReportStyle> Styles { get; set; } = [];
}
