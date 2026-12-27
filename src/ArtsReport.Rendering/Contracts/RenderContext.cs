using ArtsReport.Layout;
using ArtsReport.Layout.Output;

namespace ArtsReport.Rendering;

/// <summary>
/// 表示报表渲染上下文。
/// </summary>
public sealed class RenderContext
{
    /// <summary>获取或设置本次渲染用途。默认按文件导出过滤，预览和打印入口需显式选择各自用途。</summary>
    public RenderPurpose Purpose { get; set; } = RenderPurpose.Export;

    /// <summary>
    /// 获取或设置布局文档。
    /// </summary>
    public ReportLayoutDocument LayoutDocument { get; set; } = new();

    /// <summary>
    /// 获取或设置输出格式。
    /// </summary>
    public RenderFormat Format { get; set; } = RenderFormat.Html;

    /// <summary>
    /// 获取或设置渲染标题。
    /// </summary>
    public string Title { get; set; } = "ArtsReport";

    /// <summary>获取或设置输出文档作者。</summary>
    public string? Author { get; set; }

    /// <summary>获取或设置输出文档主题或说明。</summary>
    public string? Subject { get; set; }

    /// <summary>获取或设置输出文档的逗号分隔关键字。</summary>
    public string? Keywords { get; set; }

    /// <summary>获取或设置创建原始报表模板的应用程序名称。</summary>
    public string? Creator { get; set; }

    /// <summary>
    /// 获取或设置当前输出格式的专用选项对象；渲染器只读取自身声明的选项类型，其他格式安全忽略。
    /// 该对象属于单次渲染上下文，避免并发请求修改共享渲染器状态。
    /// </summary>
    public object? FormatOptions { get; set; }
}
