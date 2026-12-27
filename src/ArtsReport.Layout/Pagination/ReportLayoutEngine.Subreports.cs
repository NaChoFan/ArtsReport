using ArtsReport.Core;

namespace ArtsReport.Layout;

public sealed partial class ReportLayoutEngine
{
    /// <summary>识别本行唯一的可见内部数据页。多个并排的子页及静态片段沿用各自的设计位置。</summary>
    /// <param name="components">本行已经展开并完成可见性求值的组件。</param>
    /// <returns>符合条件的子报表下标，没有唯一候选时返回负数。</returns>
    private static int FindSingleDataSubreport(IReadOnlyList<LayoutComponent> components)
    {
        int found = -1;
        for (int index = 0; index < components.Count; index++)
        {
            if (components[index] is not { IsVisible: true, Content: SubreportLayoutContent { DataPageHeight: > 0 } }) continue;
            if (found >= 0) return -1;
            found = index;
        }
        return found;
    }

    /// <summary>用完整子页替换外层带尾部的占位高度。负上偏移移入外框，保持纸面位置并避免首行被裁切。</summary>
    /// <param name="component">仅属于本次布局的内部数据页组件及展开内容。</param>
    /// <param name="top">子页第一条记录的逻辑起点，单位毫米。</param>
    /// <returns>分栏后的实际行高总和，单位毫米，不重复计入向上超出的内容。</returns>
    private static double PlaceDataSubreport(LayoutComponent component, double top)
    {
        var content = (SubreportLayoutContent)component.Content!;
        double height = content.DataPageHeight!.Value;
        double overflow = 0;
        foreach (var child in content.ExpandedComponents)
            overflow = Math.Max(overflow, -child.Bounds.Top);
        if (overflow > 0)
        {
            foreach (var child in content.ExpandedComponents)
                child.Bounds = child.Bounds with { Top = child.Bounds.Top + overflow };
        }
        component.Bounds = component.Bounds with { Top = top - overflow, Height = height + overflow };
        return height;
    }

    /// <summary>找出由内部子报表引用的页面。只影响本遍顶层排版，保留模型中的原页面、可见性及独立附页。</summary>
    /// <param name="report">带有内部页面定义的报表。</param>
    /// <returns>应由子报表组件展开的实际页面对象，不按名称批量删除同名页。</returns>
    private static HashSet<ReportPage> FindSubreportPages(ReportDocument report)
    {
        HashSet<ReportPage> targets = [];
        if (report.Pages.Count < 2) return targets;

        var pages = new Dictionary<string, ReportPage>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in report.Pages)
            if (!string.IsNullOrWhiteSpace(page.Name)) pages.TryAdd(page.Name, page);

        HashSet<ContainerObject> visited = [];
        foreach (var owner in report.Pages)
        {
            visited.Clear();
            var components = new Stack<ReportComponent>(owner.Bands.SelectMany(band => band.Components));
            while (components.TryPop(out var component))
            {
                // 代码搭建的容器可能被复用，查找目标时每页每个容器只遍历一次。
                if (component is ContainerObject container && visited.Add(container))
                    foreach (var child in container.Components) components.Push(child);
                if (component is SubreportObject { InlineReport: null, ReportPageName: { Length: > 0 } name }
                    && pages.TryGetValue(name, out var target) && target != owner)
                    targets.Add(target);
            }
        }

        // 循环引用时保留入口，让原有嵌套深度诊断仍能显示。
        if (report.Pages.FirstOrDefault(page => page.Visible) is { } first &&
            report.Pages.All(page => !page.Visible || targets.Contains(page)))
            targets.Remove(first);
        return targets;
    }

    /// <summary>在以子报表为原点的连续区域复用带规划、分组、分栏和数据行求值。内联布局不重置或累加主报表汇总。</summary>
    /// <param name="subreport">解析得到的内部页面视图。</param>
    /// <param name="options">当前执行的求值、取消和样式选项。</param>
    /// <param name="depth">进入目标页后的子报表层数，调用前已检查深度限制。</param>
    /// <returns>相对组件原点定位的子项及其全部行占用的毫米高度，含最后一行的底部留白。</returns>
    internal static (List<LayoutComponent> Components, double Height) LayoutSubreportPage(ReportDocument subreport, ReportLayoutOptions options, int depth)
    {
        var source = subreport.Pages[0];
        var page = new ReportPage
        {
            Name = source.Name,
            Bands = source.Bands,
            TitleBeforeHeader = source.TitleBeforeHeader,
            Settings = new PageSettings
            {
                Width = source.Settings.Width - source.Settings.LeftMargin - source.Settings.RightMargin,
                Height = 0, UnlimitedHeight = true,
                LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0,
            },
        };
        var context = options.ExecutionContext;
        int previousDepth = options.SubreportDepth;
        var previousFooter = context.FooterRows;
        try
        {
            options.SubreportDepth = depth;
            context.FooterRows = null;
            var layout = new ReportLayoutDocument();
            new ReportLayoutEngine().LayoutPage(PageBandSelection.VisiblePage(page, options), layout, options, subreport.DataRelations, null, null);
            List<LayoutComponent> components = [];
            double top = 0;
            foreach (var part in layout.Pages)
            {
                // 显式换页产生的后续段按实际带高继续排列，纸张页码始终属于外层。
                foreach (var band in part.Bands)
                {
                    if (top > 0) MoveBandToTop(band, top + band.Bounds.Top);
                    components.AddRange(band.Components);
                }
                top = part.Bands.Select(band => band.Bounds.Bottom).DefaultIfEmpty(top).Max();
            }
            return (components, top);
        }
        finally
        {
            options.SubreportDepth = previousDepth;
            context.FooterRows = previousFooter;
        }
    }
}
