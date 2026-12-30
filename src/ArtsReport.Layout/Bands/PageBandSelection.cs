using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>在准备阶段选择实际输出的带。所有分支依赖局部计划，不写回共享的页面、带或脚本。</summary>
internal static class PageBandSelection
{
    /// <summary>剔除静态隐藏带，保留页眉和页脚作为挂接点，使它们的子带仍能按页独立选择。</summary>
    /// <param name="page">模板中的源页面。</param>
    /// <param name="options">本次布局的逐页显示规则。</param>
    /// <returns>无隐藏带时复用原对象，否则返回共享源组件的页面视图。</returns>
    internal static ReportPage VisiblePage(ReportPage page, ReportLayoutOptions options)
    {
        if (page.Bands.TrueForAll(b => b.Visible)) return page;
        // 折叠时仍须读数据计算组头。是否实际输出数据行与组尾由每个组的展开状态决定。
        var groupData = page.Bands.FirstOrDefault(b => DetailToggle.FindGroupToggle(page, b) != null);
        var group = groupData == null ? null : page.Bands.First(b => b.Kind == ReportBandKind.GroupHeader);
        var visible = page.Bands.Where(b => b.Visible || b.Kind is ReportBandKind.PageHeader or ReportBandKind.PageFooter
            || group != null && (b == groupData || b.Kind == ReportBandKind.GroupFooter && b.GroupHeaderName == group.Name)
            || options.PageChildVisibility?.ContainsKey(b) == true).ToList();
        return new ReportPage
        {
            Id = page.Id, Name = page.Name, Settings = page.Settings, Bands = visible,
            Watermark = page.Watermark, OutlineExpression = page.OutlineExpression,
            TitleBeforeHeader = page.TitleBeforeHeader, Visible = page.Visible,
            PrintOnPreviousPage = page.PrintOnPreviousPage,
        };
    }

    /// <summary>按逻辑页码判断固定带及其子带的奇偶页范围。高度预留和实际绘制使用同一条件。</summary>
    internal static bool MatchesPage(ReportBand band, int number) => band.PageParity switch
    {
        ReportPageParity.Odd => number % 2 != 0,
        ReportPageParity.Even => number % 2 == 0,
        _ => true,
    };

    /// <summary>按模板顺序遍历固定带和嵌套子带。显式栈和已访问集合避免循环引用或重复名称重复绘制。</summary>
    /// <param name="page">当前准备的页面。</param>
    /// <param name="kind">页眉或页脚。</param>
    /// <param name="number">当前逻辑页码，从一开始。</param>
    /// <param name="options">当前准备绑定的开关映射。</param>
    /// <returns>依次需要绘制的带实例，隐藏的子带不增加高度。</returns>
    internal static IEnumerable<ReportBand> FixedBands(ReportPage page, ReportBandKind kind, int number, ReportLayoutOptions options)
    {
        var roots = page.Bands.Where(b => b.Kind == kind);
        if (!page.Bands.Exists(b => b.Kind == ReportBandKind.Child))
            return roots.Where(b => b.Visible && MatchesPage(b, number));
        return IncludeChildren(page, roots, number, options);
    }

    /// <summary>仅为含子带的页面建立父名索引，每个实例每个物理页最多进入一次。</summary>
    /// <param name="page">含所有子带的页面视图。</param>
    /// <param name="roots">固定区域的根带。</param>
    /// <param name="number">当前逻辑页码。</param>
    /// <param name="options">本轮布局绑定规则。</param>
    /// <returns>从根带开始依次输出可见的父子带。</returns>
    private static IEnumerable<ReportBand> IncludeChildren(ReportPage page, IEnumerable<ReportBand> roots, int number, ReportLayoutOptions options)
    {
        var children = page.Bands.Where(b => b.Kind == ReportBandKind.Child && !string.IsNullOrEmpty(b.ParentBandName))
            .ToLookup(b => b.ParentBandName!, StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<ReportBand>(roots.Reverse());
        HashSet<ReportBand> visited = [];
        while (pending.TryPop(out var band))
        {
            if (!visited.Add(band)) continue;
            bool show = options.PageChildVisibility?.GetValueOrDefault(band)?.Invoke(number) ?? band.Visible;
            if (show && MatchesPage(band, number)) yield return band;
            foreach (var child in children[band.Name].Reverse()) pending.Push(child);
        }
    }

    /// <summary>按真实数据记录设置分页标记。第一条记录前不换页，自动分页不影响事件计数。</summary>
    /// <param name="plans">本次布局独有的带计划列表，按实际打印顺序排列。</param>
    /// <param name="options">仅明确识别为计数分页的数据带才提供正数间隔。</param>
    internal static void ApplyRecordBreaks(List<BandLayoutPlan> plans, ReportLayoutOptions options)
    {
        if (options.RecordBreakIntervals is not { Count: > 0 } intervals) return;
        Dictionary<ReportBand, int> seen = [];
        foreach (var plan in plans)
        {
            if (plan.DataRow is null || plan.Band.Kind != ReportBandKind.Data ||
                !intervals.TryGetValue(plan.Band, out int size) || size <= 0) continue;
            int count = seen.GetValueOrDefault(plan.Band);
            if (count > 0 && count % size == 0) plan.ForcePageBreakBefore = true;
            seen[plan.Band] = count + 1;
        }
    }
}
