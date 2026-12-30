namespace ArtsReport.Core;

/// <summary>
/// 表示报表中的文本组件，可显示静态文本、字段绑定或表达式结果。
/// </summary>
public class TextObject : ReportComponent
{
    /// <summary>
    /// 获取或设置文本内容。
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>获取或设置是否解释文本中的基础 HTML 格式标记。默认按原文显示。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HtmlTags { get; set; }

    /// <summary>获取或设置是否允许在本次预览纸面上填写文本。输入不会写回设计稿。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Editable { get; set; }

    /// <summary>获取或设置相邻数据行之间的横向步长，单位为毫米。首行沿用组件左边距，跨组或换页时继续按本次数据带的绝对行号计算。</summary>
    public double RowStepX { get; set; }

    /// <summary>
    /// 获取或设置文本表达式。为空时使用 <see cref="Text"/>。
    /// </summary>
    public string? Expression { get; set; }

    /// <summary>
    /// 获取或设置导出时使用的数字或日期格式代码，例如 `#,##0.00`。
    /// </summary>
    public string? FormatString { get; set; }
    /// <summary>获取或设置表达式结果的原生数字/货币/百分比显示配置，与Excel格式代码独立；混合文本逐表达式格式化。</summary>
    public ReportNumberFormat? NumberFormat { get; set; }
    /// <summary>获取或设置日期/时间/自定义显示配置；与NumberFormat互斥，与导出的FormatString独立。</summary>
    public ReportValueFormat? ValueFormat { get; set; }

    /// <summary>获取或设置第二个及后续表达式的有序显示策略；第一项仍由NumberFormat/ValueFormat保存。空值/隐藏值占位置，超出列表的表达式回退第一项，不循环列表。</summary>
    public List<ReportExpressionFormat> AdditionalFormats { get; set; } = [];

    /// <summary>
    /// 获取或设置是否隐藏表达式计算得到的数值零；混合文本中的静态前后缀不受影响。
    /// </summary>
    public bool HideZeros { get; set; }

    /// <summary>
    /// 获取或设置需要隐藏的表达式字符串值；比较使用当前区域设置下的 <c>ToString()</c> 结果。
    /// </summary>
    public string HideValue { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置表达式结果为 <see langword="null"/> 时显示的替代文字。
    /// </summary>
    public string NullValue { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置是否计算文本中的表达式；关闭时按原样显示文本。
    /// </summary>
    public bool AllowExpressions { get; set; } = true;

    /// <summary>
    /// 获取或设置表达式起止分隔符，两个分隔符以逗号分开；默认值为 <c>[,]</c>。
    /// </summary>
    public string Brackets { get; set; } = "[,]";

    /// <summary>
    /// 获取或设置是否在组件宽度内自动换行。
    /// </summary>
    public bool WordWrap { get; set; } = true;

    /// <summary>获取或设置普通文本是否按每行文字的实际宽度绘制下划线。默认关闭，不影响字重、字号或换行。</summary>
    public bool Underline { get; set; }

    /// <summary>获取或设置是否显式取消命名字体中的下划线。默认继承，已有内联下划线始终优先。</summary>
    public bool SuppressStyleUnderline { get; set; }

    /// <summary>按普通文本的内联设置和所引用样式解析逐行下划线，不改变旧模板的布尔属性契约。</summary>
    /// <param name="style">已按名称匹配的样式，未引用或未找到时为空。</param>
    /// <returns>普通文本需要绘制下划线时返回真，分格文本和邮编固定返回假。</returns>
    public bool ResolveUnderline(ReportStyle? style) => this is not (CellularTextObject or ZipCodeObject)
        && (Underline || (!SuppressStyleUnderline && style is { ApplyFont: true, Underline: true }));

    /// <summary>获取或设置普通文本四边的非负毫米留白。空引用保留旧绘制行为，显式零表示文字可用整个外框。</summary>
    public ReportPadding? Padding { get; set; }

    /// <summary>
    /// 获取或设置是否在运行时按最终文本和字体自动计算组件宽度。
    /// </summary>
    public bool AutoWidth { get; set; }

    /// <summary>
    /// 获取或设置文本水平对齐方式。
    /// </summary>
    public TextHorizontalAlignment HorizontalAlignment { get; set; } = TextHorizontalAlignment.Left;

    /// <summary>
    /// 获取或设置文本垂直对齐方式。
    /// </summary>
    public TextVerticalAlignment VerticalAlignment { get; set; } = TextVerticalAlignment.Top;

    /// <summary>获取或设置文本顺时针旋转角度，单位为度。</summary>
    public double Angle { get; set; }

    /// <summary>获取或设置文本超出边界时的裁剪方式。</summary>
    public TextTrimming Trimming { get; set; }

    /// <summary>获取或设置文本自动缩小策略。</summary>
    public TextAutoShrinkMode AutoShrink { get; set; }

    /// <summary>获取或设置自动缩小时允许的最小字号，单位为磅。</summary>
    public double AutoShrinkMinSize { get; set; } = 6;

    /// <summary>获取或设置行高倍率；零表示使用字体默认行高。</summary>
    public double LineHeight { get; set; }

    /// <summary>获取或设置固定毫米行高；正值优先于LineHeight倍率，零保留既有倍率/字体默认语义。用于原生像素行高转换，不随字体或条件样式改变。</summary>
    public double FixedLineHeight { get; set; }

    /// <summary>
    /// 获取或设置 DataBand 相邻记录出现相同文本时的处理方式；默认逐条显示。
    /// </summary>
    public TextDuplicateMode Duplicates { get; set; }
}
