using ArtsReport.Core;

namespace ArtsReport.Layout;

public sealed partial class ReportLayoutEngine
{
    /// <summary>并排内页以相同的切分线跨页。先确定完整行边界，再提交分页，避免标题与整张超高数据带分离。</summary>
    private bool TryLayoutParallelSubreports(BandLayoutPlan plan, LayoutBand band, BandPaginationContext pagination,
        ReportLayoutOptions options)
    {
        if (band.Bounds.Bottom <= pagination.ContentBottom || plan.Band.PrintOnBottom || plan.ColumnCount > 1 ||
            band.Components.Count < 2 || band.Components.Any(c => !c.IsVisible ||
                c.Content is not SubreportLayoutContent { DataPageHeight: > 0 } ||
                Math.Abs(c.Bounds.Top - band.Bounds.Top) > .000001)) return false;
        var columns = band.Components.OrderBy(c => c.Bounds.Left).ToArray();
        for (int i = 1; i < columns.Length; i++)
            if (columns[i - 1].Bounds.Right > columns[i].Bounds.Left + .000001) return false;

        var children = columns.SelectMany(c => c.GetChildren()).OrderBy(c => c.Bounds.Top).ToArray();
        if (children.Length == 0 || children[0].Bounds.Top < 0) return false;
        var fresh = pagination.ContentBottom - pagination.ContentTop;
        var remaining = pagination.ContentBottom - pagination.CursorY;
        var slices = new List<(double Start, double End, bool NewPage)>();
        double start = 0, end = 0;
        bool newPage = false;
        // 重叠的单元格和同一行的元素形成不可拆分的区间。任何区间高于整页时沿用原有布局策略。
        for (int index = 0; index < children.Length;)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            double top = children[index].Bounds.Top;
            double bottom = children[index++].Bounds.Bottom;
            while (index < children.Length && children[index].Bounds.Top < bottom - .000001)
                bottom = Math.Max(bottom, children[index++].Bounds.Bottom);
            if (bottom - start > remaining + .000001)
            {
                if (end > start) slices.Add((start, end, newPage));
                remaining = fresh;
                start = top;
                newPage = true;
                if (bottom - top > fresh + .000001) return false;
            }
            end = Math.Max(end, bottom);
        }
        if (end > start) slices.Add((start, end, newPage));
        if (slices.Count < 2) return false;
        foreach (var part in slices)
        {
            if (part.NewPage) pagination.BeginNewPage(_componentLayoutFactory, options);
            double height = part.End - part.Start;
            var segment = new LayoutBand
            {
                SourceName = band.SourceName, Kind = band.Kind,
                Bounds = new LayoutRectangle(pagination.ContentLeft, pagination.CursorY, pagination.ContentWidth, height),
            };
            foreach (var column in columns)
            {
                var source = (SubreportLayoutContent)column.Content!;
                var items = source.ExpandedComponents.Where(c => c.Bounds.Top >= part.Start - .000001 && c.Bounds.Top < part.End - .000001)
                    .Select(c => c.CopyAt(c.Bounds with { Top = c.Bounds.Top - part.Start })).ToList();
                if (items.Count == 0) continue;
                var bounds = column.Bounds with
                {
                    Left = pagination.ContentLeft + column.Bounds.Left - band.Bounds.Left, Top = pagination.CursorY,
                    Height = items.Max(c => c.Bounds.Bottom),
                };
                segment.Components.Add(column.CopyAt(bounds, new SubreportLayoutContent
                {
                    TemplateReference = source.TemplateReference, DataSourceName = source.DataSourceName,
                    ExpandedComponents = items, DataPageHeight = bounds.Height,
                }));
            }
            pagination.AddBand(plan.Band, segment, plan);
            pagination.AdvanceColumnRow(height, true);
        }
        if (plan.DataRow is not null) pagination.AddPageDataRow(plan.DataRow);
        return true;
    }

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
    /// <param name="printOnParent">是否使用当前父行和字典关系限制目标页的根数据带。</param>
    /// <returns>相对组件原点定位的子项及其全部行占用的毫米高度，含最后一行的底部留白。</returns>
    internal static (List<LayoutComponent> Components, double Height) LayoutSubreportPage(ReportDocument subreport, ReportLayoutOptions options, int depth, bool printOnParent)
    {
        var source = subreport.Pages[0];
        var page = new ReportPage
        {
            Name = source.Name,
            Bands = source.Bands,
            TitleBeforeHeader = source.TitleBeforeHeader,
            PrintOnPreviousPage = source.PrintOnPreviousPage,
            Settings = new PageSettings
            {
                Width = source.Settings.Width - source.Settings.LeftMargin - source.Settings.RightMargin,
                ColumnCount = source.Settings.ColumnCount, ColumnWidth = source.Settings.ColumnWidth,
                ColumnPositions = source.Settings.ColumnPositions,
                Height = 0, UnlimitedHeight = true,
                LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0,
            },
        };
        var context = options.ExecutionContext;
        int previousDepth = options.SubreportDepth;
        var previousFooter = context.FooterRows;
        // 内页共享报表字典，但每次展开的统计范围只属于该内页。预测量和并排栏之间不能累加两次。
        var totals = subreport.Totals.Where(total => string.IsNullOrEmpty(total.EvaluatorBandName) ||
            page.Bands.Any(band => string.Equals(band.Name, total.EvaluatorBandName, StringComparison.OrdinalIgnoreCase))).ToArray();
        var outerTotals = totals.Length == 0 ? null : context.TotalValues.ToArray();
        try
        {
            options.SubreportDepth = depth;
            context.FooterRows = null;
            var layout = new ReportLayoutDocument();
            (string Source, ReportDataRow Row)? parent = printOnParent && context.CurrentRow is { } row &&
                context.CurrentDataSourceName is { Length: > 0 } name ? (name, row) : null;
            var tracker = outerTotals is null ? null : new ReportTotalTracker(totals, context);
            if (outerTotals is not null)
                foreach (var (totalName, value) in outerTotals)
                    if (!context.TotalValues.ContainsKey(totalName)) context.SetTotalValue(totalName, value);
            new ReportLayoutEngine().LayoutPage(PageBandSelection.VisiblePage(page, options), layout, options, subreport, null, tracker, parentScope: parent);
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
            if (outerTotals is not null)
            {
                context.ClearTotals();
                foreach (var (name, value) in outerTotals) context.SetTotalValue(name, value);
            }
        }
    }
}
