using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>描述任意深度容器子对象在最外层容器预览中的累计位置及直接父级。</summary>
/// <param name="Owner">子组件的直接父容器。</param>
/// <param name="Component">当前操作的组件。</param>
/// <param name="Left">相对左边界的横坐标，单位为毫米。</param>
/// <param name="Top">相对上边界的纵坐标，单位为毫米。</param>
/// <param name="Depth">子组件相对最外层容器的嵌套深度。</param>
internal sealed record ContainerChildPlacement(
    ContainerObject Owner,
    ReportComponent Component,
    double Left,
    double Top,
    int Depth);
