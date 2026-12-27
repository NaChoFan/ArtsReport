namespace ArtsReport.Layout;

/// <summary>
/// 表示报表布局生成的文档大纲节点，用于 PDF 书签树与 Web 查看器目录导航。
/// </summary>
public sealed class LayoutOutlineNode
{
    /// <summary>获取或设置大纲节点显示文本。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>获取或设置目标物理页码（从 1 开始）。</summary>
    public int PageNumber { get; set; } = 1;

    /// <summary>获取或设置目标位置在页面中的顶部坐标（毫米）。</summary>
    public double Top { get; set; }

    /// <summary>获取或设置关联的书签标识（可选）。</summary>
    public string? Bookmark { get; set; }

    /// <summary>获取或设置此项是否可进入导出文件的大纲。组件生成的项同时受祖先容器限制。</summary>
    public bool Exportable { get; set; } = true;

    /// <summary>获取或设置此项是否可进入打印文件的大纲。组件生成的项同时受祖先容器限制。</summary>
    public bool Printable { get; set; } = true;

    /// <summary>获取或设置子节点集合。</summary>
    public List<LayoutOutlineNode> Children { get; set; } = [];
}
