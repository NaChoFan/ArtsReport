using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示文本组件布局内容。
/// </summary>
public sealed class TextLayoutContent
{
    /// <summary>获取或设置显式启用的基础 HTML 原文。普通输出和测量使用去除标签后的正文。</summary>
    public string? FormattedHtml { get; set; }

    /// <summary>获取或设置普通文本或单元格的毫米留白，非空时替代绘制端旧隐式留白。</summary>
    public ReportPadding? Padding { get; set; }

    /// <summary>是否按普通文本的外框裁剪。开启时仍然在留白后的内容框测量、换行和对齐。</summary>
    public bool ClipToObjectBounds { get; set; }
    /// <summary>获取或设置本行文字的阅读方向。双向文本保留原始字符顺序，由显示端按段落方向整形。</summary>
    public bool RightToLeft { get; set; }
    /// <summary>
    /// 获取或设置文本内容。
    /// </summary>
    public string Text
    {
        get => _text;
        set
        {
            // 去重等后处理可以替换正文，旧的视觉行不能使已隐藏的文字重新出现。
            if (value != _text) MeasuredLines = null;
            _text = value;
        }
    }

    private string _text = string.Empty;

    /// <summary>准备时冻结的各联名称。普通文本和已选定副本的打印视图不携带这组名称。</summary>
    internal string[]? CopyNames { get; set; }

    /// <summary>按从一开始的份号创建打印专用正文。只更新文字及其度量缓存，不修改准备结果的页面和布局。</summary>
    /// <param name="index">本批作业中从一开始的份号，超过已配置名称时使用最后一行。</param>
    /// <returns>已消费副本名称的文本视图，再次执行打印过滤也不会回退到第一份。</returns>
    internal TextLayoutContent ForCopy(int index)
    {
        if (CopyNames is not { Length: > 1 } names) return this;
        var copy = (TextLayoutContent)MemberwiseClone();
        copy.Text = names[Math.Min(index, names.Length - 1)];
        copy.CopyNames = null;
        return copy;
    }

    /// <summary>只有具备独立打印名称、尚未选定具体份号的准备文本才需要分份输出。</summary>
    internal bool NeedsCopyName => CopyNames is { Length: > 1 };

    /// <summary>指示本次准备是否使用旧宿主普通文字的字形回退和测量留量。不会回写模板。</summary>
    public bool UseLegacyFontMetrics { get; internal set; }

    /// <summary>获取布局阶段按最终字体测得的视觉行。空引用表示由输出端按原有方式折行。</summary>
    public IReadOnlyList<string>? MeasuredLines { get; internal set; }
    /// <summary>获取或设置纯表达式的真实数值；混合文本、隐藏值和分页文字片段为空，不把显示文字转换为业务数值。</summary>
    public double? NumericValue { get; set; }
    /// <summary>获取或设置纯表达式的日期钟表值；DateOnly补零时刻，DateTimeOffset保留其偏移下的钟表字段、不保留时区标记或转UTC。混合/隐藏/分页片段不登记整段日期。</summary>
    public DateTime? DateTimeValue { get; set; }
    /// <summary>获取或设置纯表达式完整时长或TimeOnly钟表分量；保留原ticks和天数，导出换算成日比例，不与日期序列混用。</summary>
    public TimeSpan? TimeSpanValue { get; set; }
    /// <summary>获取或设置是否必须保留显示文本，不允许导出器猜数、布尔或公式；真实原值可仍保留用于诊断。</summary>
    public bool PreserveText { get; set; }

    /// <summary>
    /// 获取或设置是否在可用宽度内自动换行。
    /// </summary>
    public bool WordWrap { get; set; } = true;

    /// <summary>获取或设置普通文本的逐行下划线开关。下划线沿用最终文字颜色，不占用额外行高。</summary>
    public bool Underline { get; set; }

    /// <summary>
    /// 获取或设置水平对齐方式。
    /// </summary>
    public TextHorizontalAlignment HorizontalAlignment { get; set; }

    /// <summary>
    /// 获取或设置垂直对齐方式。
    /// </summary>
    public TextVerticalAlignment VerticalAlignment { get; set; }

    /// <summary>获取或设置顺时针旋转角度。</summary>
    public double Angle { get; set; }

    /// <summary>获取或设置溢出裁剪方式。</summary>
    public TextTrimming Trimming { get; set; }

    /// <summary>获取或设置行高倍率；零表示默认行高。</summary>
    public double LineHeight { get; set; }

    /// <summary>获取或设置已确定的固定毫米行高；正值优先于倍率及字体指标，零沿用原行为。</summary>
    public double FixedLineHeight { get; set; }

    /// <summary>获取或设置默认行高是否采用本行实际字体指标；表格样式启用，普通文本默认保留字号倍率，显式LineHeight优先。</summary>
    public bool UseFontMetricsLineHeight { get; set; }

    /// <summary>获取或设置是否以逐字符分格方式绘制文本。</summary>
    public bool IsCellular { get; set; }

    /// <summary>获取或设置逐字符格阵独立的边框线型。</summary>
    public ReportBorderStyle CellBorderStyle { get; set; }

    /// <summary>获取或设置已经由布局层确定的单元格集合。</summary>
    public List<CellularTextLayoutCell> Cells { get; set; } = [];
}

/// <summary>表示逐字符文本中的一个确定单元格，坐标相对于组件左上角。</summary>
public sealed class CellularTextLayoutCell
{
    /// <summary>获取或设置单元格边界，单位为毫米。</summary>
    public LayoutRectangle Bounds { get; set; }

    /// <summary>获取或设置单元格内的字符；空字符串表示保留空格。</summary>
    public string Text { get; set; } = string.Empty;
}
