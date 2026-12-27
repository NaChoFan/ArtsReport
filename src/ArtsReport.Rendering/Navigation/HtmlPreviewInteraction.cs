using ArtsReport.Layout;

namespace ArtsReport.Rendering.Navigation;

/// <summary>通过渲染上下文的格式选项向交互式 HTML 预览提供导航标记。导出与打印忽略这些选项。</summary>
public sealed class HtmlPreviewInteraction
{
    /// <summary>获取可选的命令分配器。输入物理页和明细组件，返回不含参数正文的命令标识，空值表示不允许点击。</summary>
    public Func<int, LayoutComponent, string?>? DetailCommand { get; init; }

    /// <summary>获取用于分组折叠的可选层级解析器。组头从零开始计数，其他带或无法辨识的组头返回空。</summary>
    public Func<LayoutBand, int?>? GroupLevel { get; init; }
}
