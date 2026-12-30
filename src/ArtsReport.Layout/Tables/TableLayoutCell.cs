using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示布局结果中的表格单元格。
/// </summary>
public sealed class TableLayoutCell
{
    /// <summary>获取或设置本次交互预览生成的矩阵命令标识。命令只在会话内有效，不能作为代码执行。</summary>
    public string? PreviewTableCommand { get; set; }

    /// <summary>矩阵趋势行按数据顺序保存的原始指标值，只在本次布局的最终尺寸确定后生成图形。</summary>
    internal IReadOnlyList<double>? MatrixTrend { get; set; }

    /// <summary>矩阵明细占其所在列总计的比率，最终尺寸确定后将其变为进度条。</summary>
    internal double? MatrixProgress { get; set; }

    /// <summary>获取或设置只供 HTML 预览处理明细跳转的 JSON 参数，不作为模板属性保存。</summary>
    public string? MatrixDetailPayload { get; set; }

    /// <summary>获取或设置 HTML 预览时鼠标悬停单元格的背景色，不改变纸面上的颜色。</summary>
    public string? MatrixHoverBackground { get; set; }

    /// <summary>当前记录已求值的子对象，坐标相对本格。分页可共享只读快照，输出时按片段位置复制外壳。</summary>
    internal IReadOnlyList<LayoutComponent> Components { get; set; } = [];

    /// <summary>源格的分页身份；只在布局快照之间共享，不写入模板、不按内容相等判重。</summary>
    internal object? PaginationValueOrigin { get; set; }
    /// <summary>获取或设置已验证的显式毫米留白；与源模板隔离，null使用历史输出策略。</summary>
    public ArtsReport.Core.ReportPadding? Padding { get; set; }
    /// <summary>获取或设置文字自动折行，显式换行始终保留；分页副本与导出共同消费。</summary>
    public bool WordWrap { get; set; } = true;

    /// <summary>获取或设置跨页合并格是否接续剩余文字；false保留原生续页重复全文策略。</summary>
    public bool CanBreak { get; set; } = true;

    /// <summary>表头合并前的明确源逻辑列，角区跨度不能改变后续列标题的定位；不进入模板或导出。</summary>
    internal int? MatrixHeaderColumn { get; set; }
    /// <summary>原生二维角区格，允许隐藏模板中的覆盖文字；数值区不使用此标记。</summary>
    internal bool MatrixCornerCell { get; set; }
    /// <summary>仅标记由Matrix父路径合并生成的标题，允许续页重复；普通模板RowSpan保持原子语义。</summary>
    internal bool MatrixParentHeader { get; set; }

    /// <summary>复制已求值的格及全部样式，分页只能调整副本跨度，不再次求值或修改源布局。</summary>
    internal TableLayoutCell CloneForPagination()
    {
        PaginationValueOrigin ??= new object();
        var result = (TableLayoutCell)MemberwiseClone(); result.BorderSides = BorderSides?.Clone(); result.Padding = Padding?.Clone(); return result;
    }

    /// <summary>仅供Matrix条件求值保留源角色与未格式化聚合，不进入导出或写回模板。</summary>
    internal TableCell? MatrixTemplate { get; set; }
    /// <summary>Matrix正文原始聚合，不因未配置Excel格式而丢失条件判断依据。</summary>
    internal double? MatrixAggregateValue { get; set; }
    /// <summary>
    /// 获取或设置单元格文本。
    /// </summary>
    public string Text
    {
        get => _text;
        set
        {
            // 去重、续页拆分等操作替换正文后，不能继续显示原格的视觉行。
            if (value != _text) MeasuredLines = null;
            _text = value;
        }
    }
    private string _text = string.Empty;

    /// <summary>获取适应可打印宽度后按当前格实际字体冻结的视觉行。为空时由输出端按原有策略折行。</summary>
    public IReadOnlyList<string>? MeasuredLines { get; internal set; }

    /// <summary>获取冻结视觉行的基线间距，单位为毫米。只在有视觉行时使用。</summary>
    public double MeasuredLineHeight { get; internal set; }

    /// <summary>
    /// 获取或设置列跨度。
    /// </summary>
    public int ColumnSpan { get; set; }

    /// <summary>
    /// 获取或设置行跨度。
    /// </summary>
    public int RowSpan { get; set; }
    /// <summary>获取或设置单元格字体族覆盖值。</summary>
    public string? FontFamily { get; set; }
    /// <summary>获取或设置单元格前景色覆盖值。</summary>
    public string? Foreground { get; set; }

    /// <summary>获取或设置单元格背景色覆盖值。</summary>
    public string? Background { get; set; }

    /// <summary>获取或设置单元格字体大小覆盖值。</summary>
    public double? FontSize { get; set; }

    /// <summary>获取或设置单元格加粗覆盖值。</summary>
    public bool? Bold { get; set; }

    /// <summary>获取或设置单元格斜体覆盖值。</summary>
    public bool? Italic { get; set; }

    /// <summary>获取或设置结构化导出使用的数字、日期或钟表/累计时长格式代码；与业务原值分开保存。</summary>
    public string? FormatString { get; set; }

    /// <summary>获取或设置结构化导出的原始有限数值；为空时仍从Text识别。用于避免带百分比或货币的显示文字丢失数值类型。</summary>
    public double? NumericValue { get; set; }
    /// <summary>获取或设置纯表达式日期钟表值；DateOnly补零时刻，DateTimeOffset只保留其偏移下的钟表字段，结构化导出不保留时区标记或隐式转UTC。</summary>
    public DateTime? DateTimeValue { get; set; }
    /// <summary>获取或设置纯表达式完整时长或钟表分量；TimeSpan不丢天数，TimeOnly转为一天内的时长。</summary>
    public TimeSpan? TimeSpanValue { get; set; }
    /// <summary>获取或设置显示文本类型边界；启用时不猜测数字、布尔或公式。</summary>
    public bool PreserveText { get; set; }

    /// <summary>获取或设置水平对齐方式。</summary>
    public TextHorizontalAlignment HorizontalAlignment { get; set; } = TextHorizontalAlignment.Left;

    /// <summary>获取或设置垂直对齐方式。</summary>
    public TextVerticalAlignment VerticalAlignment { get; set; } = TextVerticalAlignment.Top;

    /// <summary>获取或设置边线覆盖；为空时继承表格默认边线。</summary>
    public ReportBorderLines? BorderLines { get; set; }

    /// <summary>获取或设置边框颜色覆盖。</summary>
    public string? BorderColor { get; set; }

    /// <summary>获取或设置边框宽度覆盖。</summary>
    public double? BorderWidth { get; set; }
    /// <summary>获取或设置单元格统一边线样式快照；null使用历史实线默认。</summary>
    public ReportBorderStyle? BorderStyle { get; set; }
    /// <summary>获取或设置与源模板隔离的四边实线覆盖。</summary>
    public ReportBorderSides? BorderSides { get; set; }
}
