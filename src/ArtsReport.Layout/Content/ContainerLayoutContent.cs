namespace ArtsReport.Layout;

/// <summary>
/// 表示容器组件完成表达式求值后的嵌套布局内容。
/// </summary>
public sealed class ContainerLayoutContent
{
    /// <summary>
    /// 获取或设置相对于容器左上角的子布局组件；集合顺序同时表示绘制层级。
    /// </summary>
    public List<LayoutComponent> Components { get; set; } = [];
}
