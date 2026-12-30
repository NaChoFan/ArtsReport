using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace ArtsReport.Core;

/// <summary>
/// 表示表格中的一个单元格。
/// </summary>
public sealed class TableCell : IJsonOnDeserialized, IJsonOnSerializing
{
    /// <summary>获取或设置原生单元格名称，供模板往返及后续命名引用使用；复制正文不覆盖目标格身份。</summary>
    public string? Name { get; set; }

    /// <summary>
    /// 获取或设置普通表格中叠放在单元格正文之上的文本、复选框、条码与字段图片，按集合顺序绘制。
    /// 位置以合并区域左上角为原点，单位为毫米，不叠加正文留白。覆盖格仅保存对象，不参与求值。
    /// </summary>
    [XmlArrayItem("TextObject", typeof(TextObject))]
    [XmlArrayItem("CheckBoxObject", typeof(CheckBoxObject))]
    [XmlArrayItem("PictureObject", typeof(PictureObject))]
    [XmlArrayItem("BarcodeObject", typeof(BarcodeObject))]
    public List<ReportComponent> Components { get; set; } = [];

    /// <summary>判断对象是否具有普通单元格能完整保存和输出的类型。文本派生类有独立的模板语义，不能降级为普通文本。</summary>
    /// <param name="component">拟嵌入的对象，空引用视为无效。</param>
    /// <returns>仅普通文本、复选框、条码和绑定数据字段的图片返回真。</returns>
    public static bool SupportsComponent(ReportComponent? component) =>
        component is CheckBoxObject or BarcodeObject || component is PictureObject { SourceKind: PictureSourceKind.DataField } picture
            && !string.IsNullOrWhiteSpace(picture.Source) && string.IsNullOrWhiteSpace(picture.ImageSourceExpression)
            || component?.GetType() == typeof(TextObject);

    /// <summary>读取 JSON 后检查子对象，防止组件基类的多态注册放宽单元格的能力范围。</summary>
    void IJsonOnDeserialized.OnDeserialized() => ValidateComponents();

    /// <summary>写入 JSON 前检查模型，避免产生无法重新打开的模板。</summary>
    void IJsonOnSerializing.OnSerializing() => ValidateComponents();

    /// <summary>校验 JSON 的单元格子对象集合。旧模板缺少该属性时仍使用空集合。</summary>
    /// <exception cref="JsonException">集合为空引用、含空项或含不支持的对象时抛出。</exception>
    private void ValidateComponents()
    {
        if (Components is null || !Components.TrueForAll(SupportsComponent))
            throw new JsonException($"单元格“{Name}”的子对象只支持普通文本、复选框、条码和数据字段图片。");
    }

    /// <summary>获取或设置显式毫米内留白；null保留历史绘制路径，非空零值表示明确无留白。</summary>
    public ReportPadding? Padding { get; set; }
    /// <summary>获取或设置是否按单元格宽度自动折行；关闭仍保留显式换行，默认true保持既有表格行为。</summary>
    public bool WordWrap { get; set; } = true;

    /// <summary>获取或设置跨页合并格是否接续剩余文字；true按行分段，false续页重新显示完整文字。需表格允许拆分。</summary>
    public bool CanBreak { get; set; } = true;

    /// <summary>
    /// 获取或设置单元格文本。
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置单元格表达式。为空时使用 <see cref="Text"/>。
    /// </summary>
    public string? Expression { get; set; }

    /// <summary>获取或设置是否计算文本及显式表达式；关闭时按原文输出并保留Office文本类型，不规范化字面量字段路径。默认true兼容历史产品模板。</summary>
    public bool AllowExpressions { get; set; } = true;

    /// <summary>
    /// 获取或设置单元格列跨度。
    /// </summary>
    public int ColumnSpan { get; set; } = 1;

    /// <summary>
    /// 获取或设置单元格行跨度。
    /// </summary>
    public int RowSpan { get; set; } = 1;

    /// <summary>获取或设置单元格字体族覆盖；为空时继承表格组件。</summary>
    public string? FontFamily { get; set; }

    /// <summary>获取或设置单元格前景色覆盖；为空时继承表格组件。</summary>
    public string? Foreground { get; set; }

    /// <summary>获取或设置单元格背景色覆盖；为空时继承表格组件。</summary>
    public string? Background { get; set; }

    /// <summary>获取或设置单元格字号覆盖，单位为磅；为空时继承表格组件。</summary>
    public double? FontSize { get; set; }

    /// <summary>获取或设置单元格粗体覆盖；为空时继承表格组件。</summary>
    public bool? Bold { get; set; }

    /// <summary>获取或设置单元格斜体覆盖；为空时继承表格组件。</summary>
    public bool? Italic { get; set; }

    /// <summary>获取或设置 XLSX 等结构化导出使用的数字或日期格式代码。</summary>
    public string? FormatString { get; set; }

    /// <summary>获取或设置独立于Excel格式的原生数字/货币/百分比显示配置；与ValueFormat互斥，空不使用数值策略。</summary>
    public ReportNumberFormat? NumberFormat { get; set; }
    /// <summary>获取或设置日期/时间/自定义显示配置；与NumberFormat互斥，不把.NET格式码当作Excel格式。</summary>
    public ReportValueFormat? ValueFormat { get; set; }

    /// <summary>获取或设置第二个及后续表达式的有序显示策略；第一项沿用NumberFormat/ValueFormat，超出列表回退第一项。空值和隐藏值不跳过位置。</summary>
    public List<ReportExpressionFormat> AdditionalFormats { get; set; } = [];

    /// <summary>获取或设置单元格条件样式，按声明顺序匹配后叠加；不执行模板正文表达式。</summary>
    public List<ReportConditionalFormat> ConditionalFormats { get; set; } = [];

    /// <summary>获取或设置单元格水平对齐方式。</summary>
    public TextHorizontalAlignment HorizontalAlignment { get; set; } = TextHorizontalAlignment.Left;

    /// <summary>获取或设置单元格垂直对齐方式。</summary>
    public TextVerticalAlignment VerticalAlignment { get; set; } = TextVerticalAlignment.Top;

    /// <summary>获取或设置单元格边线覆盖；为空时继承表格默认边线。</summary>
    public ReportBorderLines? BorderLines { get; set; }

    /// <summary>获取或设置单元格边框颜色覆盖。</summary>
    public string? BorderColor { get; set; }

    /// <summary>获取或设置单元格边框宽度覆盖，单位为像素语义宽度。</summary>
    public double? BorderWidth { get; set; }
    /// <summary>获取或设置四边统一样式；null保留旧模板实线默认，可被逐边Style覆盖。声明保留不等同于绘制能力已完成。</summary>
    public ReportBorderStyle? BorderStyle { get; set; }
    /// <summary>获取或设置四边实线覆盖；不改变BorderLines，空字段继承统一颜色/宽度。</summary>
    public ReportBorderSides? BorderSides { get; set; }
}
