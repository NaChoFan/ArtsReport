namespace ArtsReport.Layout;

/// <summary>
/// 表示布局结果中的组件。
/// </summary>
public sealed class LayoutComponent
{
    /// <summary>获取该文本是否跨越后续明细行。合并格要在后续各行底色之上绘制。</summary>
    public bool IsMergedDuplicate { get; internal set; }

    /// <summary>当前地物的显示名称，供预览明细标题引用，不进入准备文件。</summary>
    [System.Text.Json.Serialization.JsonIgnore, System.Xml.Serialization.XmlIgnore]
    public string? MapRegionLabel { get; internal set; }

    /// <summary>获取或设置普通文本或复选框是否从表格单元格定位而来。电子表格将其作为浮动对象绘制，保留底层合并格和原值。</summary>
    public bool IsTableCellComponent { get; set; }

    /// <summary>获取或设置文本或复选框能否在交互式预览中临时填写。</summary>
    public bool Editable { get; set; }

    /// <summary>
    /// 获取或设置源组件名称。
    /// </summary>
    public string SourceName { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置组件类型。
    /// </summary>
    public string ComponentKind { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置组件布局区域。
    /// </summary>
    public LayoutRectangle Bounds { get; set; }

    /// <summary>
    /// 获取或设置组件布局内容。
    /// </summary>
    public object? Content { get; set; }

    /// <summary>获取或设置组件是否参与最终渲染。</summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>获取或设置源组件是否允许在 Band 分段时拆分内容。</summary>
    public bool CanBreak { get; set; }

    /// <summary>获取或设置组件是否需要在 Band 最终高度确定后延伸到底部。</summary>
    public bool GrowToBottom { get; set; }

    /// <summary>获取或设置条件格式计算后的前景色。</summary>
    public string? Foreground { get; set; }

    /// <summary>获取或设置条件格式计算后的背景色。</summary>
    public string? Background { get; set; }
    /// <summary>获取或设置与组件原点对齐的背景位图纹理。</summary>
    public ArtsReport.Core.ReportTextureFill? TextureFill { get; set; }
    /// <summary>获取或设置文字笔画内显示的独立位图纹理。</summary>
    public ArtsReport.Core.ReportTextureFill? TextTextureFill { get; set; }

    /// <summary>获取或设置上半区的玻璃高光混合比例。</summary>
    public double GlassBlend { get; set; }

    /// <summary>获取或设置条件格式计算后的字体大小。</summary>
    public double? FontSize { get; set; }

    /// <summary>获取或设置字体族名称。</summary>
    public string? FontFamily { get; set; }

    /// <summary>获取或设置需要绘制的边框线。</summary>
    public ArtsReport.Core.ReportBorderLines BorderLines { get; set; }

    /// <summary>获取或设置边框颜色。</summary>
    public string BorderColor { get; set; } = "#000000";

    /// <summary>获取或设置边框宽度。</summary>
    public double BorderWidth { get; set; } = 1;
    /// <summary>获取或设置导出器可使用的数字或日期格式代码。</summary>
    public string? FormatString { get; set; }

    /// <summary>获取或设置条件格式计算后的加粗状态。</summary>
    public bool Bold { get; set; }

    /// <summary>获取或设置条件格式计算后的斜体状态。</summary>
    public bool Italic { get; set; }

    /// <summary>获取或设置求值后的超链接类型。</summary>
    public ArtsReport.Core.ReportHyperlinkKind HyperlinkKind { get; set; }

    /// <summary>获取或设置求值后的超链接目标值。</summary>
    public string? HyperlinkValue { get; set; }

    /// <summary>获取或设置超链接是否在新标签页打开。</summary>
    public bool HyperlinkOpenInNewTab { get; set; }

    /// <summary>获取或设置明细报表别名或同模板页面名。仅作为匹配宿主授权规则的文本，不表示可直接访问文件。</summary>
    public string? DetailTarget { get; set; }

    /// <summary>获取或设置接收当前行链接求值结果的目标参数完整路径。空值表示无参数导航。</summary>
    public string? DetailParameterName { get; set; }

    /// <summary>获取或设置求值后的组件书签名称。</summary>
    public string? Bookmark { get; set; }

    /// <summary>获取或设置求值后的大纲目录标题。</summary>
    public string? OutlineText { get; set; }

    /// <summary>获取或设置组件是否允许打印输出。</summary>
    public bool Printable { get; set; } = true;

    /// <summary>获取或设置组件是否允许文件导出。</summary>
    public bool Exportable { get; set; } = true;

    /// <summary>按绘制顺序枚举嵌套的布局对象。子报表只返回已展开的内容，不读取外部模板。</summary>
    /// <returns>容器或内联子报表中相对父级定位的直接子项，叶节点返回空集合。</returns>
    public IReadOnlyList<LayoutComponent> GetChildren() => Content switch
    {
        ContainerLayoutContent container => container.Components,
        SubreportLayoutContent subreport => subreport.ExpandedComponents,
        _ => Array.Empty<LayoutComponent>(),
    };

    /// <summary>为分页片段或嵌套输出复制组件外壳，保留已经求值的格式、链接、书签和输出限制。</summary>
    /// <param name="bounds">替换后的布局矩形，单位为毫米。</param>
    /// <param name="content">片段内容。省略时沿用原内容，调用者必须按只读方式使用共享对象。</param>
    /// <returns>独立的组件实例，修改其位置不会影响原布局。</returns>
    internal LayoutComponent CopyAt(LayoutRectangle bounds, object? content = null)
    {
        var copy = (LayoutComponent)MemberwiseClone();
        copy.Bounds = bounds;
        copy.Content = content ?? Content;
        return copy;
    }
}
