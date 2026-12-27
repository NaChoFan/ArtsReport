using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>单次移动期间复用静止组件的边缘、中心与等距吸附边界。</summary>
internal sealed class PointerSnapTargets
{
    /// <summary>收集页面坐标，排除当前选择。累加带高以免每个带都重新遍历前面的带。</summary>
    /// <param name="page">发生拖动的报表页面。</param>
    /// <param name="selection">参加本次拖动的组件。</param>
    internal PointerSnapTargets(ReportPage page, IEnumerable<ReportComponent> selection)
    {
        HashSet<ReportComponent> selected = selection.ToHashSet();
        List<double> xTargets = [];
        List<double> yTargets = [];
        List<DesignerAxisBounds> xBounds = [];
        List<DesignerAxisBounds> yBounds = [];
        double ownerTop = 0;
        foreach (ReportBand band in page.Bands)
        {
            foreach (ReportComponent component in band.Components)
            {
                if (selected.Contains(component)) continue;
                xTargets.Add(component.Left);
                xTargets.Add(component.Left + component.Width / 2);
                xTargets.Add(component.Left + component.Width);
                double pageTop = ownerTop + component.Top;
                yTargets.Add(pageTop);
                yTargets.Add(pageTop + component.Height / 2);
                yTargets.Add(pageTop + component.Height);
                var box = DesignerLineGeometry.Bounds(component);
                xBounds.Add(new DesignerAxisBounds(box.Left, box.Width));
                yBounds.Add(new DesignerAxisBounds(ownerTop + box.Top, box.Height));
            }
            ownerTop += band.Height;
        }
        // 边缘吸附按原图层顺序决定等距离优先级，只有等间隔查找使用按起点稳定排序的数组。
        XTargets = xTargets;
        YTargets = yTargets;
        XBounds = xBounds.OrderBy(bounds => bounds.Start).ToArray();
        YBounds = yBounds.OrderBy(bounds => bounds.Start).ToArray();
    }

    /// <summary>垂直参考线的横坐标。</summary>
    internal IReadOnlyList<double> XTargets { get; }

    /// <summary>水平参考线的页面纵坐标。</summary>
    internal IReadOnlyList<double> YTargets { get; }

    /// <summary>按左边界排序的水平范围。</summary>
    internal DesignerAxisBounds[] XBounds { get; }

    /// <summary>按上边界排序的垂直范围。</summary>
    internal DesignerAxisBounds[] YBounds { get; }
}
