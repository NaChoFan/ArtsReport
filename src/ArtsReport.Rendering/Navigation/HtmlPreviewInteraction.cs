using ArtsReport.Layout;

namespace ArtsReport.Rendering.Navigation;

/// <summary>通过渲染上下文的格式选项向交互式 HTML 预览提供导航标记。导出与打印忽略这些选项。</summary>
public sealed class HtmlPreviewInteraction
{
    /// <summary>获取预览中允许点击并查看正文的文本对象及其纯文本提示前缀。</summary>
    public IReadOnlyDictionary<string, string>? TextMessages { get; init; }

    /// <summary>获取可选的命令分配器。输入物理页和明细组件，返回不含参数正文的命令标识，空值表示不允许点击。</summary>
    public Func<int, LayoutComponent, string?>? DetailCommand { get; init; }

    /// <summary>分配预览本次主行的展开命令。返回值必须是短期标识，不能把字段值或模板表达式嵌入 HTML。</summary>
    public Func<string, string, string>? ToggleDetailCommand { get; init; }

    /// <summary>登记已冻结的矩阵明细参数，返回仅在本次预览有效的不透明指令。不得将原始参数置入网页。</summary>
    public Func<string, string>? MatrixDetailCommand { get; init; }

    /// <summary>按当前布局中的饼图或环图分类登记后续明细，只返回当前预览允许使用的短期编号。</summary>
    public Func<LayoutComponent, string, string?>? ChartDetailCommand { get; init; }

    /// <summary>获取用于分组折叠的可选层级解析器。组头从零开始计数，其他带或无法辨识的组头返回空。</summary>
    public Func<LayoutBand, int?>? GroupLevel { get; init; }
}
