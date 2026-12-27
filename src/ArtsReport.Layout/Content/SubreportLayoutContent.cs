namespace ArtsReport.Layout;

/// <summary>
/// 表示子报表组件布局内容。
/// </summary>
public sealed class SubreportLayoutContent
{
    /// <summary>获取或设置具名内部数据页展开后的完整带高，单位毫米。静态片段和诊断占位没有独立带高。</summary>
    internal double? DataPageHeight { get; set; }

    /// <summary>
    /// 获取或设置子报表模板引用。
    /// </summary>
    public string TemplateReference { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置传递给子报表的数据源名称。
    /// </summary>
    public string? DataSourceName { get; set; }

    /// <summary>
    /// 获取或设置渲染诊断信息。为空表示可以正常渲染。
    /// </summary>
    public string? DiagnosticMessage { get; set; }

    /// <summary>
    /// 获取展开后的内联子报表组件。坐标相对于子报表组件左上角。
    /// </summary>
    public List<LayoutComponent> ExpandedComponents { get; set; } = [];
}
