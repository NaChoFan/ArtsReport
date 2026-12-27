using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>将设计起点和有方向的位移转换为命中框及操作柄。命中余量只存在于屏幕坐标中。</summary>
internal static class DesignerLineGeometry
{
    /// <summary>获取组件在直接父级内的非负外框，反向直线取两端最小坐标。</summary>
    /// <param name="component">保持原始方向的模板组件。</param>
    /// <returns>用于选择、平移和对齐的毫米外框。</returns>
    internal static LayoutRectangle Bounds(ReportComponent component) =>
        new(component.Left + Math.Min(component.Width, 0), component.Top + Math.Min(component.Height, 0),
            Math.Abs(component.Width), Math.Abs(component.Height));

    /// <summary>计算画布或嵌套容器中的命中层，向四周各增加半个控制柄，避免零轴无法选中。</summary>
    /// <param name="line">所选直线。</param>
    /// <param name="left">设计原点在命中层父级内的横坐标。</param>
    /// <param name="top">设计原点在命中层父级内的纵坐标。</param>
    /// <param name="scale">每毫米的实际屏幕像素数。</param>
    /// <returns>使用固定小数点的 CSS 几何声明。</returns>
    internal static string HitStyle(LineObject line, double left, double top, double scale)
    {
        var box = Bounds(line);
        double x = (left + box.Left - line.Left) * scale - 4;
        double y = (top + box.Top - line.Top) * scale - 4;
        return FormattableString.Invariant($"left:{x:0.###}px;top:{y:0.###}px;width:{box.Width * scale + 8:0.###}px;height:{box.Height * scale + 8:0.###}px;");
    }

    /// <summary>普通组件提供八个控制柄，直线只给出两端，避免零宽高时控制柄互相遮挡。</summary>
    /// <param name="component">主选对象。</param>
    /// <returns>按实际画面方向排列的控制柄。</returns>
    internal static ComponentResizeHandle[] Handles(ReportComponent component)
    {
        if (component is not LineObject line) return Enum.GetValues<ComponentResizeHandle>();
        bool ascending = (line.Width < 0) ^ (line.Height < 0) ^ (line.Diagonal && line.Reverse);
        return ascending ? [ComponentResizeHandle.BottomLeft, ComponentResizeHandle.TopRight]
            : [ComponentResizeHandle.TopLeft, ComponentResizeHandle.BottomRight];
    }
}
