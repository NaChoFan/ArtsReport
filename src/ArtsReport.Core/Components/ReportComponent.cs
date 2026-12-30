using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace ArtsReport.Core;

/// <summary>
/// 表示报表组件的基础类型，提供位置、尺寸和通用行为设置。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(TextObject), "text")]
[JsonDerivedType(typeof(CellularTextObject), "cellularText")]
[JsonDerivedType(typeof(ZipCodeObject), "zipCode")]
[JsonDerivedType(typeof(PictureObject), "picture")]
[JsonDerivedType(typeof(TableObject), "table")]
[JsonDerivedType(typeof(MatrixObject), "matrix")]
[JsonDerivedType(typeof(BarcodeObject), "barcode")]
[JsonDerivedType(typeof(MapObject), "map")]
[JsonDerivedType(typeof(DigitalSignatureObject), "digitalSignature")]
[JsonDerivedType(typeof(ChartObject), "chart")]
[JsonDerivedType(typeof(SubreportObject), "subreport")]
[JsonDerivedType(typeof(GaugeObject), "gauge")]
[JsonDerivedType(typeof(RFIDLabel), "rfid")]
[JsonDerivedType(typeof(ShapeObject), "shape")]
[JsonDerivedType(typeof(LineObject), "line")]
[JsonDerivedType(typeof(CheckBoxObject), "checkbox")]
[JsonDerivedType(typeof(RichTextObject), "richtext")]
[JsonDerivedType(typeof(ContainerObject), "container")]
[XmlInclude(typeof(TextObject))]
[XmlInclude(typeof(CellularTextObject))]
[XmlInclude(typeof(ZipCodeObject))]
[XmlInclude(typeof(PictureObject))]
[XmlInclude(typeof(TableObject))]
[XmlInclude(typeof(MatrixObject))]
[XmlInclude(typeof(BarcodeObject))]
[XmlInclude(typeof(MapObject))]
[XmlInclude(typeof(DigitalSignatureObject))]
[XmlInclude(typeof(ChartObject))]
[XmlInclude(typeof(SubreportObject))]
[XmlInclude(typeof(GaugeObject))]
[XmlInclude(typeof(RFIDLabel))]
[XmlInclude(typeof(ShapeObject))]
[XmlInclude(typeof(LineObject))]
[XmlInclude(typeof(CheckBoxObject))]
[XmlInclude(typeof(RichTextObject))]
[XmlInclude(typeof(ContainerObject))]
public abstract class ReportComponent
{
    /// <summary>获取或设置组件背景的内嵌位图纹理；为空时沿用颜色填充。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReportTextureFill? TextureFill { get; set; }

    /// <summary>获取或设置正文笔画使用的独立纹理；为空时沿用文字颜色。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReportTextureFill? TextTextureFill { get; set; }

    /// <summary>
    /// 获取或设置组件唯一标识。
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 获取或设置组件名称。
    /// </summary>
    public string Name { get; set; } = "Component1";

    /// <summary>
    /// 获取或设置组件左侧位置，单位为毫米。
    /// </summary>
    public double Left { get; set; }

    /// <summary>
    /// 获取或设置组件顶部位置，单位为毫米。
    /// </summary>
    public double Top { get; set; }

    /// <summary>
    /// 获取或设置组件宽度，单位为毫米。
    /// </summary>
    public virtual double Width { get; set; } = 30;

    /// <summary>
    /// 获取或设置组件高度，单位为毫米。
    /// </summary>
    public virtual double Height { get; set; } = 8;

    /// <summary>
    /// 获取或设置组件是否参与预览、打印和导出；设计器仍以占位轮廓显示隐藏组件。
    /// </summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>获取或设置是否仅在换页后重复的组头或表头中显示此组件。首次出现的原带不显示续页标记。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RepeatedBandOnly { get; set; }

    /// <summary>获取或设置逐行求值的可见条件。空白时沿用 IsVisible，非空时须返回布尔值，再应用条件格式。</summary>
    public string? VisibleExpression { get; set; }

    /// <summary>
    /// 获取或设置组件是否在设计器中锁定位置、尺寸和删除操作。
    /// </summary>
    public bool IsLocked { get; set; }
    /// <summary>
    /// 获取或设置组件是否可以根据内容增长。
    /// </summary>
    public bool CanGrow { get; set; }

    /// <summary>
    /// 获取或设置组件是否可以根据内容收缩。
    /// </summary>
    public bool CanShrink { get; set; }

    /// <summary>
    /// 获取或设置组件是否从当前顶部位置延伸到 Band 的运行时底部。
    /// </summary>
    /// <remarks>
    /// Band 因其他组件的 <see cref="CanGrow"/> 增高时也会使用最终高度，常用于贯穿整条记录的背景、边框和竖线。
    /// </remarks>
    public bool GrowToBottom { get; set; }

    /// <summary>
    /// 获取或设置上方组件增长或收缩时当前组件的纵向跟随方式。
    /// </summary>
    public ReportComponentShiftMode ShiftMode { get; set; } = ReportComponentShiftMode.Always;

    /// <summary>获取或设置组件随所属 Band 尺寸变化时锚定的边缘。</summary>
    public ReportAnchorStyles Anchor { get; set; } = ReportAnchorStyles.Left | ReportAnchorStyles.Top;

    /// <summary>获取或设置组件在所属 Band 剩余区域中的停靠方式。</summary>
    public ReportDockStyle Dock { get; set; }

    /// <summary>
    /// 获取或设置组件是否允许跨页拆分。文本/富文本随启用CanBreak的Band拆分；普通表仅用于RowSpan行边界裁剪，自动纵向分页另由TableObject.VerticalPagination控制，不直接等同原生表格CanBreak。
    /// </summary>
    public bool CanBreak { get; set; }

    /// <summary>
    /// 获取或设置组件使用的样式名称。
    /// </summary>
    public string? StyleName { get; set; }

    /// <summary>获取或设置组件内联字体名称；为空时继承命名样式或导出器默认值。</summary>
    public string? FontFamily { get; set; }

    /// <summary>获取或设置组件内联字体大小，单位为磅；为空时继承命名样式或导出器默认值。</summary>
    public double? FontSize { get; set; }

    /// <summary>获取或设置组件内联前景色。</summary>
    public string? Foreground { get; set; }

    /// <summary>获取或设置组件内联背景填充色。</summary>
    public string? Background { get; set; }

    /// <summary>获取或设置玻璃填充上半部的白色混合比例。零表示纯色填充。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double GlassBlend { get; set; }

    /// <summary>获取或设置组件内联加粗状态；为空时继承命名样式。</summary>
    public bool? Bold { get; set; }

    /// <summary>获取或设置组件内联斜体状态；为空时继承命名样式。</summary>
    public bool? Italic { get; set; }
    /// <summary>获取或设置组件需要绘制的边框线。</summary>
    public ReportBorderLines BorderLines { get; set; }

    /// <summary>获取或设置组件边框颜色。</summary>
    public string BorderColor { get; set; } = "#000000";

    /// <summary>获取或设置组件边框宽度，沿用FastReport像素语义；不是毫米几何尺寸。</summary>
    public double BorderWidth { get; set; } = 1;
    /// <summary>
    /// 获取或设置按顺序应用的条件格式集合；多个条件同时命中时，后面的非空属性覆盖前面的结果。
    /// </summary>
    public List<ReportConditionalFormat> ConditionalFormats { get; set; } = [];

    /// <summary>
    /// 获取或设置组件事件脚本绑定集合，用于在设计器中维护生产模板需要的 C# 脚本入口。
    /// </summary>
    public List<ReportScriptEventBinding> ScriptEvents { get; set; } = [];

    /// <summary>
    /// 获取或设置组件的交互式超链接配置；为空或 Kind 为 None 时不输出超链接。
    /// </summary>
    public ReportHyperlink? Hyperlink { get; set; }

    /// <summary>
    /// 获取或设置组件书签表达式或静态书签名，供页内超链接跳转定位。
    /// </summary>
    public string? Bookmark { get; set; }

    /// <summary>
    /// 获取或设置组件大纲节点表达式，用于构建 PDF 书签大纲与 Web 目录树。
    /// </summary>
    public string? OutlineExpression { get; set; }

    /// <summary>
    /// 获取或设置该组件是否参与打印输出；默认 true。
    /// </summary>
    public bool Printable { get; set; } = true;

    /// <summary>获取或设置逐行求值的打印条件。空白时沿用 Printable，非空时须返回布尔值。</summary>
    public string? PrintableExpression { get; set; }

    /// <summary>
    /// 获取或设置该组件是否参与文件导出（PDF/Excel/Word 等）；默认 true。
    /// </summary>
    public bool Exportable { get; set; } = true;

    /// <summary>获取或设置逐行求值的导出条件。空白时沿用 Exportable，非空时须返回布尔值。</summary>
    public string? ExportableExpression { get; set; }
}
