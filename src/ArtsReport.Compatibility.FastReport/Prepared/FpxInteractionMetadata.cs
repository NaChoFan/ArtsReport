using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport.Prepared;

/// <summary>仅保存准备阶段的输出标志、链接求值结果和书签文字，不把外部地址当成可执行动作或数据源。</summary>
internal static class FpxInteractionMetadata
{
    internal const string Version = "7";
    internal const string DetailVersion = "8";
    /// <summary>只有版本 10 起的自有快照能区分单元格浮动对象和普通组件。</summary>
    internal const string TableCellVersion = "10";
    private const string TableCellComponent = "ArtsReport.TableCellComponent";
    private const string Printable = "ArtsReport.Printable";
    private const string Exportable = "ArtsReport.Exportable";
    private const string Bookmark = "ArtsReport.Bookmark";
    private const string Outline = "ArtsReport.OutlineText";
    private const string Kind = "ArtsReport.HyperlinkKind";
    private const string Value = "ArtsReport.HyperlinkValue";
    private const string NewTab = "ArtsReport.HyperlinkOpenInNewTab";
    private const string DetailTarget = "ArtsReport.DetailTarget";
    private const string DetailParameter = "ArtsReport.DetailParameterName";

    /// <summary>仅完整布局组件允许携带这些字段。表格单元格虽然复用文字外观，但没有对应的独立导航模型。</summary>
    internal static readonly HashSet<string> Attributes = new(StringComparer.Ordinal)
    {
        Printable, Exportable, Bookmark, Outline, Kind, Value, NewTab, DetailTarget, DetailParameter, TableCellComponent,
    };

    /// <summary>从节点名称判断是否需要新版读取器，不能因布尔值为默认值或属性内容非法就放过旧版夹带。</summary>
    /// <param name="root">生成时的页面分区或读取时已受输入预算约束的文档根。</param>
    /// <returns>是否含有本版本专用的组件元数据或独立大纲分区。</returns>
    internal static bool IsRequired(XElement root) => root.Element(FpxOutlineSnapshot.Section) is not null ||
        root.Descendants(FpxWatermarkSnapshot.Element).Any() ||
        root.DescendantsAndSelf().Attributes().Any(attribute => Attributes.Contains(attribute.Name.LocalName));

    /// <summary>明细声明要求新版读者，不能在旧快照中静默丢掉目标或接收参数。</summary>
    /// <param name="root">已检查输入预算的文档或本次生成的页面集合。</param>
    /// <returns>是否存在至少一个明细专用属性。</returns>
    internal static bool RequiresDetailVersion(XElement root) => root.DescendantsAndSelf().Attributes()
        .Any(attribute => attribute.Name.LocalName is DetailTarget or DetailParameter);

    /// <summary>按属性是否出现判断最低版本，旧文件不能通过声明假值绕过检查。</summary>
    /// <param name="root">准备页集合或经输入预算检查的快照根节点。</param>
    /// <returns>存在单元格浮动对象标记时返回真。</returns>
    internal static bool RequiresTableCellVersion(XElement root) =>
        root.DescendantsAndSelf().Attributes(TableCellComponent).Any();

    /// <summary>只允许普通文本与复选框以单元格浮动对象的身份输出。</summary>
    /// <param name="typeName">快照中实际写出或解析别名后的组件类型。</param>
    /// <returns>类型具备单元格浮动输出语义时返回真。</returns>
    private static bool CanOverlayTableCell(string typeName) => typeName is nameof(TextObject) or nameof(CheckBoxObject);

    /// <summary>把非默认输出标志和可空文字写入当前组件，保留显式空正文，普通组件不增加任何属性。</summary>
    /// <param name="element">本次新建、尚未提交到目标流的节点。</param>
    /// <param name="component">已完成求值的布局快照，写入时不修改它。</param>
    /// <exception cref="InvalidDataException">组件带有无效的浮动对象标记或本协议未定义的跳转类型。</exception>
    internal static void Write(XElement element, LayoutComponent component)
    {
        if (component.IsTableCellComponent)
        {
            if (!CanOverlayTableCell(element.Name.LocalName))
                throw new InvalidDataException("FPX单元格浮动对象只支持文本或复选框。");
            element.SetAttributeValue(TableCellComponent, true);
        }
        if (!component.Printable) element.SetAttributeValue(Printable, false);
        if (!component.Exportable) element.SetAttributeValue(Exportable, false);
        if (component.Bookmark is not null) element.SetAttributeValue(Bookmark, component.Bookmark);
        if (component.OutlineText is not null) element.SetAttributeValue(Outline, component.OutlineText);
        if (component.DetailTarget is not null || component.DetailParameterName is not null)
        {
            if (component.HyperlinkKind is not (ReportHyperlinkKind.DetailReport or ReportHyperlinkKind.DetailPage))
                throw new InvalidDataException("FPX明细目标只能用于明细报表或明细页链接。");
            element.SetAttributeValue(DetailTarget, component.DetailTarget);
            element.SetAttributeValue(DetailParameter, component.DetailParameterName);
        }
        if (component.HyperlinkKind == ReportHyperlinkKind.None && component.HyperlinkValue is null && !component.HyperlinkOpenInNewTab)
            return;

        if (!Enum.IsDefined(component.HyperlinkKind)) throw new InvalidDataException("FPX组件超链接类型无效。");
        element.SetAttributeValue(Kind, component.HyperlinkKind.ToString());
        if (component.HyperlinkValue is not null) element.SetAttributeValue(Value, component.HyperlinkValue);
        if (component.HyperlinkOpenInNewTab) element.SetAttributeValue(NewTab, true);
    }

    /// <summary>严格恢复准备值，只接受有名称的跳转类型。地址按原文保留，是否允许跳转由各输出入口统一判断。</summary>
    /// <param name="node">经过属性白名单和版本检查的快照组件。</param>
    /// <param name="component">尚未交给宿主的独立布局对象。</param>
    /// <exception cref="InvalidDataException">布尔属性无效、类型未知，或链接声明缺少类型。</exception>
    internal static void Restore(FpxPreparedXmlNode node, LayoutComponent component)
    {
        if (FpxValues.Text(node, TableCellComponent) is not null && !CanOverlayTableCell(node.TypeName))
            throw FpxDiagnostics.At("FPX单元格浮动对象只支持文本或复选框", node);
        component.IsTableCellComponent = FpxValues.Boolean(node, TableCellComponent, false);
        component.Printable = FpxValues.Boolean(node, Printable, true);
        component.Exportable = FpxValues.Boolean(node, Exportable, true);
        component.Bookmark = FpxValues.Text(node, Bookmark);
        component.OutlineText = FpxValues.Text(node, Outline);
        component.DetailTarget = FpxValues.Text(node, DetailTarget);
        component.DetailParameterName = FpxValues.Text(node, DetailParameter);
        string? kind = FpxValues.Text(node, Kind);
        if ((component.DetailTarget is not null || component.DetailParameterName is not null) &&
            kind is not (nameof(ReportHyperlinkKind.DetailPage) or nameof(ReportHyperlinkKind.DetailReport)))
            throw FpxDiagnostics.At("FPX明细字段与链接类型不匹配", node);
        if (kind is null)
        {
            if (FpxValues.Text(node, Value) is not null || FpxValues.Text(node, NewTab) is not null)
                throw FpxDiagnostics.At("FPX组件超链接缺少类型", node);
            return;
        }

        if (!Enum.TryParse(kind, false, out ReportHyperlinkKind parsed) || !Enum.IsDefined(parsed) || parsed.ToString() != kind)
            throw FpxDiagnostics.At("FPX组件超链接类型无效", node);
        component.HyperlinkKind = parsed;
        component.HyperlinkValue = FpxValues.Text(node, Value);
        component.HyperlinkOpenInNewTab = FpxValues.Boolean(node, NewTab, false);
    }
}
