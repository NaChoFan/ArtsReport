using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 提供基于 Band 的报表布局分页能力。
/// </summary>
public sealed partial class ReportLayoutEngine : IReportLayoutEngine
{
    private readonly BandLayoutPlanner _planner = new();
    private readonly ReportComponentLayoutFactory _componentLayoutFactory = new();

    /// <inheritdoc />
    public Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, ReportLayoutOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        int? pageLimit = options.PageLimit;
        if (pageLimit is <= 0) throw new ArgumentOutOfRangeException(nameof(options), "布局页数上限必须大于零，或使用空值表示不限制。");
        if (report.MaxPages > 0) pageLimit = pageLimit is int requested ? Math.Min(requested, report.MaxPages) : report.MaxPages;

        // 样式属于报表定义，布局结果必须携带计算后的字体和颜色，确保各渲染器输出一致。
        options.Styles = report.Styles;
        ReportExecutionContext executionContext = options.ExecutionContext;
        Func<string, ReportDataRow, string, object?>? previousResolver = executionContext.ResolveRelatedFieldValue;
        string? previousDataSourceName = executionContext.CurrentDataSourceName;
        int previousPageNumber = executionContext.CurrentPageNumber;
        int previousAbsolutePageNumber = executionContext.AbsolutePageNumber;
        int previousTotalPages = executionContext.TotalPages;
        var previousBookmarks = executionContext.BookmarkPages;
        var previousDialogValues = executionContext.DialogValues;
        var previousDialogFilter = executionContext.DialogFilter;
        bool previousIsFirstPass = executionContext.IsFirstPass;
        bool previousIsFinalPass = executionContext.IsFinalPass;
        CancellationToken previousCancellationToken = options.RuntimeCancellationToken;
        Func<string, ReportExecutionContext, object?>? previousEvaluator = options.EvaluateExpression;
        var previousSubreportResolver = options.ResolveSubreport;
        var previousTableContext = options.TableContext;
        var previousCopyNames = options.CopyNames;
        ReportRelationNavigator relationNavigator = new(executionContext, report.DataRelations);
        executionContext.ResolveRelatedFieldValue = relationNavigator.Resolve;
        try
        {
            options.RuntimeCancellationToken = cancellationToken;
            options.CopyNames = string.IsNullOrEmpty(report.PrintCopyNames) ? null : report.PrintCopyNames.ReplaceLineEndings("\n").Split('\n');
            executionContext.BookmarkPages = null;
            var inputs = report.Dialogs.Count == 0 ? null : new DialogInputScope(report, executionContext, relationNavigator);
            executionContext.DialogValues = inputs?.Values;
            executionContext.DialogFilter = inputs is null ? null : inputs.Accepts;
            options.ResolveSubreport ??= report.ResolveSubreport;
            if (previousEvaluator is not null)
            {
                // 统一覆盖计算字段、带规划和组件求值的同步回调边界；不让回调内取消继续写入其返回值。
                options.EvaluateExpression = (expression, context) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    object? value = previousEvaluator(expression, context);
                    cancellationToken.ThrowIfCancellationRequested();
                    return value;
                };
            }
            // 关系导航必须先于计算字段启用，使派生字段也能读取关联主表。
            CalculatedFieldProcessor.Apply(report.DataSources, options);
            ReportLayoutDocument document;
            if (report.DoublePass)
            {
                executionContext.IsFirstPass = true;
                executionContext.IsFinalPass = false;
                ReportLayoutDocument firstPassDoc = LayoutDocumentOnce(report, options, cancellationToken, pageLimit);
                executionContext.BookmarkPages = IndexBookmarks(firstPassDoc);
                executionContext.TotalPages = firstPassDoc.Pages.Count;
                executionContext.IsFirstPass = false;
                executionContext.IsFinalPass = true;
                document = LayoutDocumentOnce(report, options, cancellationToken, pageLimit);
            }
            else
            {
                executionContext.IsFirstPass = false;
                executionContext.IsFinalPass = true;
                document = LayoutDocumentOnce(report, options, cancellationToken, pageLimit);
            }
            if (options.AutoCalculateTotalPages && RequiresTotalPagesPass(report))
            {
                // TotalPages 可能改变 CanGrow 文本高度并反过来影响分页，最多迭代八次直到页数稳定。
                for (int pass = 0; pass < 8; pass++)
                {
                    int expectedTotalPages = document.Pages.Count;
                    if (executionContext.TotalPages == expectedTotalPages && report.DoublePass && pass == 0) break;
                    executionContext.TotalPages = expectedTotalPages;
                    if (report.DoublePass) executionContext.BookmarkPages = IndexBookmarks(document);
                    ReportLayoutDocument next = LayoutDocumentOnce(report, options, cancellationToken, pageLimit);
                    document = next;
                    if (next.Pages.Count == expectedTotalPages) break;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            TablePaginationValueOwnership.Apply(document, cancellationToken);
            return Task.FromResult(document);
        }
        finally
        {
            options.RuntimeCancellationToken = previousCancellationToken;
            options.ResolveSubreport = previousSubreportResolver;
            options.TableContext = previousTableContext;
            options.CopyNames = previousCopyNames;
            options.EvaluateExpression = previousEvaluator;
            executionContext.ResolveRelatedFieldValue = previousResolver;
            executionContext.CurrentDataSourceName = previousDataSourceName;
            executionContext.CurrentPageNumber = previousPageNumber;
            executionContext.AbsolutePageNumber = previousAbsolutePageNumber;
            executionContext.TotalPages = previousTotalPages;
            executionContext.BookmarkPages = previousBookmarks;
            executionContext.DialogValues = previousDialogValues;
            executionContext.DialogFilter = previousDialogFilter;
            executionContext.IsFirstPass = previousIsFirstPass;
            executionContext.IsFinalPass = previousIsFinalPass;
        }
    }

    /// <summary>按绘制顺序记录首个可见目标。物理页编号与输出导航一致，不受分组页码重置影响。</summary>
    /// <param name="document">上一遍布局完成的文档，带页数限制时只包含已生成的页。</param>
    /// <returns>可供下一遍目录表达式查询的书签索引。</returns>
    private static IReadOnlyDictionary<string, int> IndexBookmarks(ReportLayoutDocument document)
    {
        Dictionary<string, int> pages = new(StringComparer.Ordinal);
        foreach (var page in document.Pages)
        foreach (var band in page.Bands)
            CollectBookmarks(band.Components, page.PageNumber, pages);
        return pages;
    }

    /// <summary>递归处理容器及已展开的子报表，隐藏的祖先同时隐藏其子目标。</summary>
    /// <param name="items">按原绘制顺序排列的同级对象。</param>
    /// <param name="page">当前所在的物理页号。</param>
    /// <param name="pages">本次分页的目标集合，相同书签保留第一次出现的位置。</param>
    private static void CollectBookmarks(IEnumerable<LayoutComponent> items, int page, Dictionary<string, int> pages)
    {
        foreach (var item in items)
        {
            if (!item.IsVisible) continue;
            if (!string.IsNullOrWhiteSpace(item.Bookmark)) pages.TryAdd(item.Bookmark, page);
            if (item.GetChildren() is { Count: > 0 } children) CollectBookmarks(children, page, pages);
        }
    }

    /// <summary>执行一次完整分页；调用方负责设置本遍表达式上下文中的总页数估计值。</summary>
    private void LayoutDocumentOnce(ReportDocument report, ReportLayoutOptions options, CancellationToken cancellationToken, ReportLayoutDocument document, int? pageLimit)
    {
        ReportTotalTracker totalTracker = new(report.Totals, options.ExecutionContext);
        ContinuationCursor? continuation = options.SubreportDepth == 0 && options.Continuation is { } request ? new(request) : null;
        var subreportPages = FindSubreportPages(report);
        try
        {
            foreach (ReportPage page in report.Pages)
            {
                if (!page.Visible || subreportPages.Contains(page)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                var visible = PageBandSelection.VisiblePage(page, options);
                bool append = BandPaginationContext.CanAppend(visible, document);
                if (!append && pageLimit is int limit && document.Pages.Count >= limit) break;
                int startPageIndex = document.Pages.Count - (append ? 1 : 0);
                int oldBands = append ? document.Pages[startPageIndex].Bands.Count : 0;
                options.TableContext = (report, page.Settings.Width - page.Settings.LeftMargin - page.Settings.RightMargin);
                LayoutPage(visible, document, options, report, pageLimit, totalTracker, continuation);
                CollectPageOutlines(page, document, startPageIndex, options, oldBands);
            }
            if (continuation is not null && document.Pages.Count == 0)
                throw new ReportLayoutException("没有可断打的新增明细，请检查数据源和已印记录数。");
        }
        catch (ReportPageLimitReachedException reached) when (ReferenceEquals(reached.Document, document))
        {
            // 正常的受限成功：已完成页仍走后续总页数回填/表格值所有权，不吞真实错误或用户取消。
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static void CollectPageOutlines(ReportPage sourcePage, ReportLayoutDocument document, int startPageIndex, ReportLayoutOptions options, int oldBands)
    {
        if (oldBands > 0 && document.Pages[startPageIndex].Bands.Count == oldBands)
        {
            startPageIndex++;
            oldBands = 0;
        }
        if (startPageIndex >= document.Pages.Count) return;
        LayoutOutlineNode? pageNode = null;
        if (!string.IsNullOrWhiteSpace(sourcePage.OutlineExpression))
        {
            string title = ReportComponentLayoutFactory.ResolveText(string.Empty, sourcePage.OutlineExpression, options);
            if (!string.IsNullOrWhiteSpace(title))
            {
                pageNode = new LayoutOutlineNode
                {
                    Text = title,
                    PageNumber = document.Pages[startPageIndex].PageNumber,
                    Top = 0,
                };
                document.Outlines.Add(pageNode);
            }
        }

        IList<LayoutOutlineNode> targetList = pageNode is not null ? pageNode.Children : document.Outlines;
        var parents = new Dictionary<string, LayoutOutlineNode>(StringComparer.OrdinalIgnoreCase);
        LayoutOutlineNode? group = null;
        for (int i = startPageIndex; i < document.Pages.Count; i++)
        {
            ReportLayoutPage page = document.Pages[i];
            foreach (LayoutBand band in page.Bands.Skip(i == startPageIndex ? oldBands : 0))
            {
                if (band.Kind == ReportBandKind.GroupFooter) group = null;
                IList<LayoutOutlineNode> children = targetList;
                if (!string.IsNullOrWhiteSpace(band.OutlineText))
                {
                    var source = sourcePage.Bands.Find(item => item.Name == band.SourceName);
                    var node = new LayoutOutlineNode { Text = band.OutlineText, PageNumber = page.PageNumber, Top = band.Bounds.Top };
                    if (source?.ParentBandName is { } parent && parents.TryGetValue(parent, out var owner))
                        owner.Children.Add(node);
                    else if (band.Kind == ReportBandKind.Data && group != null) group.Children.Add(node);
                    else targetList.Add(node);
                    if (band.Kind == ReportBandKind.GroupHeader) group = node;
                    parents[band.SourceName] = node;
                    children = node.Children;
                }
                CollectComponentOutlines(band.Components, page.PageNumber, children);
            }
        }
    }

    /// <summary>按绘制顺序收集组件目录，将子项坐标换算到物理页并传递祖先的输出限制。</summary>
    /// <param name="components">同一层级的布局组件。</param>
    /// <param name="pageNumber">目标物理页码，从一开始。</param>
    /// <param name="targetList">当前页面的目录集合。</param>
    /// <param name="parent">父级在页面中的纵坐标与两项可用性，顶级为空。</param>
    private static void CollectComponentOutlines(IEnumerable<LayoutComponent> components, int pageNumber,
        IList<LayoutOutlineNode> targetList, (double Top, bool Printable, bool Exportable)? parent = null)
    {
        foreach (LayoutComponent component in components)
        {
            if (!component.IsVisible) continue;
            double top = (parent?.Top ?? 0) + component.Bounds.Top;
            bool printable = component.Printable && (parent?.Printable ?? true);
            bool exportable = component.Exportable && (parent?.Exportable ?? true);
            if (!string.IsNullOrWhiteSpace(component.OutlineText))
            {
                targetList.Add(new LayoutOutlineNode
                {
                    Text = component.OutlineText,
                    PageNumber = pageNumber,
                    Top = top,
                    Printable = printable,
                    Exportable = exportable,
                    Bookmark = component.Bookmark,
                });
            }

            var children = component.GetChildren();
            if (children.Count > 0)
                CollectComponentOutlines(children, pageNumber, targetList, (top, printable, exportable));
        }
    }

    /// <summary>创建并执行一次完整布局文档分页。</summary>
    private ReportLayoutDocument LayoutDocumentOnce(ReportDocument report, ReportLayoutOptions options, CancellationToken cancellationToken, int? pageLimit)
    {
        ReportLayoutDocument document = new();
        LayoutDocumentOnce(report, options, cancellationToken, document, pageLimit);
        return document;
    }

    /// <summary>判断模板是否包含必须在首次分页后回填的总页数系统变量。</summary>
    private static bool RequiresTotalPagesPass(ReportDocument report) => report.Pages
        .SelectMany(page => page.Bands)
        .SelectMany(band => band.Components)
        .Any(ComponentRequiresTotalPages);

    /// <summary>检查常用文本承载组件中的 TotalPages、TotalPages# 或 PageNofM 引用。</summary>
    private static bool ComponentRequiresTotalPages(ReportComponent component) =>
        ContainsTotalPagesVariable(component.VisibleExpression) || ContainsTotalPagesVariable(component.PrintableExpression)
        || ContainsTotalPagesVariable(component.ExportableExpression) || ContainsTotalPagesVariable(component.OutlineExpression)
        || ContainsTotalPagesVariable(component.Hyperlink?.Expression) || ContainsTotalPagesVariable(component.Bookmark)
        || component switch
    {
        TextObject text => ContainsTotalPagesVariable(text.Text) || ContainsTotalPagesVariable(text.Expression),
        RichTextObject richText => ContainsTotalPagesVariable(richText.Content) || ContainsTotalPagesVariable(richText.Expression),
        CheckBoxObject checkBox => ContainsTotalPagesVariable(checkBox.Expression),
        TableObject table => table.Rows.SelectMany(row => row.Cells)
            .Any(cell => ContainsTotalPagesVariable(cell.Text) || ContainsTotalPagesVariable(cell.Expression)
                || cell.Components?.Any(child => TableCell.SupportsComponent(child) && ComponentRequiresTotalPages(child)) == true),
        ContainerObject container => container.Components.Any(ComponentRequiresTotalPages),
        _ => false,
    };

    /// <summary>按不区分大小写方式识别会依赖最终总页数的系统变量名称。</summary>
    private static bool ContainsTotalPagesVariable(string? value) => !string.IsNullOrWhiteSpace(value)
        && (value.Contains("TotalPages", StringComparison.OrdinalIgnoreCase)
            || value.Contains("PageNofM", StringComparison.OrdinalIgnoreCase));

    private void LayoutPage(ReportPage page, ReportLayoutDocument document, ReportLayoutOptions options, ReportDocument owner, int? pageLimit, ReportTotalTracker? totalTracker, ContinuationCursor? continuation = null,
        (string Source, ReportDataRow Row)? parentScope = null)
    {
        if (page.Settings.GetColumnError() is { } error)
            throw new ReportLayoutException($"页面 {page.Name} 分栏设置无效。{error}");
        foreach (ReportBand band in page.Bands.Where(band => band.Kind is ReportBandKind.PageHeader or ReportBandKind.PageFooter or ReportBandKind.Overlay or ReportBandKind.ColumnHeader or ReportBandKind.ColumnFooter))
            if (band.Components.OfType<TableObject>().Any(table => table.Rows.Any(row => row.PageBreak || row.KeepRows > 1)
                || (table.HorizontalPagination && table.Columns.Any(column => column.PageBreak || column.KeepColumns > 1))))
                throw new ReportLayoutException($"{band.Kind}固定区域的Table行列分页尚未实现，请把需要分页的表格移入正文带。");
        List<BandLayoutPlan> plans = _planner.CreatePlans(page, options.ExecutionContext, owner.DataRelations, continuation, options.EvaluateExpression, parentScope, owner);
        bool resumeHere = continuation is not null && document.Pages.Count == 0;
        if (continuation is not null)
        {
            int first = plans.FindIndex(plan => plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null);
            if (first < 0) return;
            if (resumeHere) plans.RemoveRange(0, first);
        }
        BandPaginationContext pagination = new(page, document, pageLimit, options.Styles);
        AcrossThenDownLayoutState acrossColumns = new();
        DownThenAcrossLayoutState downColumns = new();
        if (resumeHere)
        {
            pagination.StartContinuation(continuation!.StartMillimeters);
        }
        else
        {
            pagination.ApplyWatermarkIfNeeded(options);
            pagination.AddOverlayIfNeeded(_componentLayoutFactory, options);
        }
        PageBandSelection.ApplyRecordBreaks(plans, options);
        if (!resumeHere && page.TitleBeforeHeader)
        {
            foreach (BandLayoutPlan titlePlan in plans.Where(item => item.IsTitlePlan))
            {
                LayoutBand(titlePlan, pagination, options, acrossColumns, downColumns, totalTracker);
            }
            pagination.AddHeadersIfNeeded(_componentLayoutFactory, options);
            foreach (BandLayoutPlan plan in ExpandVirtualDetails(plans.Where(item => !item.IsTitlePlan)))
            {
                LayoutBand(plan, pagination, options, acrossColumns, downColumns, totalTracker);
            }
        }
        else
        {
            if (!resumeHere)
            {
                pagination.AddHeadersIfNeeded(_componentLayoutFactory, options);
            }
            foreach (BandLayoutPlan plan in ExpandVirtualDetails(plans))
            {
                LayoutBand(plan, pagination, options, acrossColumns, downColumns, totalTracker);
            }
        }

        pagination.CommitPage(_componentLayoutFactory, options);
    }

    /// <summary>在每条虚拟记录之后输出嵌套分组，不提前复制每轮明细。</summary>
    private static IEnumerable<BandLayoutPlan> ExpandVirtualDetails(IEnumerable<BandLayoutPlan> plans)
    {
        foreach (var plan in plans)
        {
            yield return plan;
            if (plan.VirtualDetails is { } children)
                foreach (var child in children) yield return child;
        }
    }

    private void LayoutBand(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options, AcrossThenDownLayoutState acrossColumns, DownThenAcrossLayoutState downColumns, ReportTotalTracker? totalTracker)
    {
        if (plan.Band.Kind is ReportBandKind.PageHeader or ReportBandKind.PageFooter or ReportBandKind.Overlay or ReportBandKind.ColumnHeader or ReportBandKind.ColumnFooter)
        {
            return;
        }

        bool isColumnBlock = plan.ColumnCount > 1 && plan.ColumnOwnerBand is not null;
        bool isDownColumnPlan = isColumnBlock && plan.ColumnLayout == DataBandColumnLayout.DownThenAcross;
        bool isAcrossColumnPlan = isColumnBlock && plan.ColumnLayout == DataBandColumnLayout.AcrossThenDown;
        if (downColumns.Band is not null && (!isDownColumnPlan || !downColumns.IsFor(plan.ColumnOwnerBand!)))
        {
            // 异常或扩展规划器插入其他 Band 时也要先收束列流，避免后续内容覆盖较深的栏位。
            pagination.CursorY = Math.Max(pagination.CursorY, downColumns.MaximumBottom);
            downColumns.Reset();
        }
        if (acrossColumns.OwnerBand is not null && (!isAcrossColumnPlan || !acrossColumns.IsFor(plan.ColumnOwnerBand!)))
        {
            pagination.CursorY = Math.Max(pagination.CursorY, acrossColumns.MaximumBottom);
            acrossColumns.Reset();
        }

        ReportDataRow? previousRow = options.ExecutionContext.CurrentRow;
        IReadOnlyList<ReportDataRow>? previousGroupRows = options.ExecutionContext.CurrentGroupRows;
        string? previousDataSourceName = options.ExecutionContext.CurrentDataSourceName;
        var previousNumbers = options.ExecutionContext.RowNumbers;
        var previousHeaderCount = options.ExecutionContext.HeaderCount;
        options.ExecutionContext.RowNumbers = plan.RowNumbers;
        options.ExecutionContext.CurrentRow = plan.DataRow;
        options.ExecutionContext.CurrentGroupRows = plan.AggregateRows;
        options.ExecutionContext.CurrentDataSourceName = plan.EffectiveDataSourceName;
        if (totalTracker is { HasTotals: true } && plan.DataRow is not null)
        {
            totalTracker.Accumulate(plan.Band, options);
        }
        try
        {
            options.ExecutionContext.HeaderCount = plan.HeaderCount;
            int logicalPageNumberBeforeBand = pagination.CurrentPage.LogicalPageNumber;
            bool resetAppliedToCurrentPage = false;
            bool forcePageBreak = plan.ForcePageBreakBefore && pagination.HasBodyContent;
            if (forcePageBreak)
            {
                pagination.BeginNewPage(_componentLayoutFactory, options, plan.Band.ResetPageNumber);
            }
            else if (plan.Band.ResetPageNumber)
            {
                // FastReport 允许不换物理页直接重置逻辑页码；常规模板仍建议与 StartNewPage 一起启用。
                pagination.ResetCurrentPageNumber(options);
                resetAppliedToCurrentPage = true;
            }

            if (isDownColumnPlan)
            {
                LayoutDownThenAcrossBand(plan, pagination, options, downColumns);
                return;
            }
            if (isAcrossColumnPlan)
            {
                LayoutAcrossThenDownBand(plan, pagination, options, acrossColumns);
                return;
            }

            LayoutBand layoutBand = CreateLayoutBand(plan.Band, pagination, options);
            ApplyColumnPlacement(plan, pagination, layoutBand);
            if (plan.Band.PrintOnBottom && layoutBand.Components.Any(component => component.Content is TableLayoutContent table && HasTableRowDirectives(table)))
                throw new ReportLayoutException("Table行分页与PrintOnBottom贴底组合尚未实现，请使用普通报表带。");
            if (TryLayoutHorizontalMatrix(plan, layoutBand, pagination, options)) return;
            if (TryLayoutParallelSubreports(plan, layoutBand, pagination, options)) return;
            if (TryLayoutBottomAnchoredBand(plan, layoutBand, pagination, options))
            {
                return;
            }
            if (TryLayoutPagedTable(plan, layoutBand, pagination, options))
            {
                return;
            }
            if (TryLayoutBreakableBand(plan, layoutBand, pagination, options))
            {
                return;
            }

            double keepWithNextHeight = plan.KeepWithNextPlans is { Count: > 0 }
                ? MeasureBandPlansHeight(plan.KeepWithNextPlans, options)
                : plan.KeepWithNextHeight;
            double requiredHeight = layoutBand.Bounds.Height + keepWithNextHeight;
            double freshPageHeight = pagination.ContentBottom - pagination.ContentTop;
            // 整块本身高于单页正文时不能反复制造空白页，此时退回逐 Band 自然分页。
            bool canKeepOnOnePage = requiredHeight <= freshPageHeight;
            bool bandNeedsPageBreak = layoutBand.Bounds.Bottom > pagination.ContentBottom
                && (layoutBand.Bounds.Height <= freshPageHeight || pagination.HasBodyContent);
            bool keepBlockNeedsPageBreak = keepWithNextHeight > 0
                && canKeepOnOnePage
                && layoutBand.Bounds.Bottom + keepWithNextHeight > pagination.ContentBottom;
            bool naturalPageBreak = bandNeedsPageBreak || keepBlockNeedsPageBreak;
            if (naturalPageBreak)
            {
                if (resetAppliedToCurrentPage)
                {
                    // 当前分组实际尚未输出，先恢复上一分组的页码，再让新页从 1 开始。
                    pagination.SetCurrentPageNumber(logicalPageNumberBeforeBand, options);
                }
                pagination.BeginNewPage(_componentLayoutFactory, options, plan.Band.ResetPageNumber);
                // 根带用当前根行重复组头；嵌套明细换页时由重复入口暂借其根记录上下文。
                LayoutRepeatedGroupHeaders(plan, pagination, options);
                layoutBand = CreateLayoutBand(plan.Band, pagination, options);
                ApplyColumnPlacement(plan, pagination, layoutBand);
            }

            pagination.AddBand(plan.Band, layoutBand, plan);
            pagination.AdvanceColumnRow(layoutBand.Bounds.Height, plan.IsColumnRowEnd);
            if (plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null)
            {
                pagination.AddPageDataRow(plan.DataRow);
            }
        }
        finally
        {
            if (totalTracker is { HasTotals: true })
            {
                totalTracker.NotifyBandPrinted(plan.Band, options.ExecutionContext);
            }
            options.ExecutionContext.CurrentRow = previousRow;
            options.ExecutionContext.RowNumbers = previousNumbers;
            options.ExecutionContext.HeaderCount = previousHeaderCount;
            options.ExecutionContext.CurrentGroupRows = previousGroupRows;
            options.ExecutionContext.CurrentDataSourceName = previousDataSourceName;
        }
    }

    /// <summary>把启用 PrintOnBottom 的 Band 贴靠正文区底部；当前页空间不足时换页并重复活动组头。</summary>
    private bool TryLayoutBottomAnchoredBand(BandLayoutPlan plan, LayoutBand layoutBand, BandPaginationContext pagination, ReportLayoutOptions options)
    {
        if (!plan.Band.PrintOnBottom) return false;
        double targetTop = pagination.ContentBottom - layoutBand.Bounds.Height;
        if (pagination.CursorY > targetTop && pagination.HasBodyContent)
        {
            pagination.BeginNewPage(_componentLayoutFactory, options);
            LayoutRepeatedGroupHeaders(plan, pagination, options);
            layoutBand = CreateLayoutBand(plan.Band, pagination, options);
            ApplyColumnPlacement(plan, pagination, layoutBand);
            targetTop = pagination.ContentBottom - layoutBand.Bounds.Height;
        }

        MoveBandToTop(layoutBand, Math.Max(pagination.CursorY, targetTop));
        pagination.AddBand(plan.Band, layoutBand, plan);
        pagination.CursorY = layoutBand.Bounds.Bottom;
        if (plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null) pagination.AddPageDataRow(plan.DataRow);
        return true;
    }

    /// <summary>整体纵向平移 Band 及其全部组件，保留运行时样式和内容实例。</summary>
    internal static void MoveBandToTop(LayoutBand band, double top)
    {
        double offset = top - band.Bounds.Top;
        band.Bounds = band.Bounds with { Top = top };
        foreach (LayoutComponent component in band.Components)
        {
            component.Bounds = component.Bounds with { Top = component.Bounds.Top + offset };
        }
    }

    /// <summary>按安全组件边界拆带。超过整页的可填写表单即使没有设置允许拆分，也不能整体移至空白页并截掉余下问题。</summary>
    private bool TryLayoutBreakableBand(BandLayoutPlan plan, LayoutBand sourceBand, BandPaginationContext pagination, ReportLayoutOptions options)
    {
        if (sourceBand.Bounds.Bottom <= pagination.ContentBottom) return false;
        if (!plan.Band.CanBreak && !(plan.Band.Kind == ReportBandKind.Data
            && sourceBand.Bounds.Height > pagination.ContentBottom - pagination.ContentTop + .0001
            && sourceBand.Components.Any(component => component.Editable))) return false;
        double sourceTop = sourceBand.Bounds.Top;
        double totalHeight = sourceBand.Bounds.Height;
        double segmentStart = 0;
        bool firstPart = true;
        while (segmentStart < totalHeight - .0001)
        {
            double availableHeight = pagination.ContentBottom - pagination.CursorY;
            if (availableHeight <= .0001 && pagination.HasBodyContent)
            {
                BeginBreakContinuation(plan, pagination, options);
                continue;
            }

            double segmentEnd = Math.Min(totalHeight, segmentStart + Math.Max(.0001, availableHeight));
            segmentEnd = FindSafeBandBreak(sourceBand.Components, sourceTop, segmentStart, segmentEnd, pagination.HasBodyContent);
            if (segmentEnd <= segmentStart + .0001)
            {
                if (pagination.HasBodyContent)
                {
                    BeginBreakContinuation(plan, pagination, options);
                    continue;
                }
                // 单个不可拆对象高于整页正文时允许溢出，但必须完整保留，避免无限分页。
                segmentEnd = FindForcedBandBreak(sourceBand.Components, sourceTop, segmentStart, totalHeight);
            }

            List<LayoutComponent> components = CreateBandBreakComponents(sourceBand.Components, sourceTop, pagination.CursorY, segmentStart, segmentEnd);
            double segmentHeight = Math.Max(.0001, segmentEnd - segmentStart);
            pagination.AddBand(plan.Band, new LayoutBand
            {
                SourceName = sourceBand.SourceName,
                Kind = sourceBand.Kind,
                Background = sourceBand.Background,
                TextureFill = sourceBand.TextureFill,
                BorderLines = sourceBand.BorderLines,
                BorderColor = sourceBand.BorderColor,
                BorderStyle = sourceBand.BorderStyle,
                BorderWidth = sourceBand.BorderWidth,
                OutlineText = firstPart ? sourceBand.OutlineText : null,
                Bounds = new LayoutRectangle(sourceBand.Bounds.Left, pagination.CursorY, sourceBand.Bounds.Width, segmentHeight),
                Components = components,
            }, plan);
            pagination.CursorY += segmentHeight;
            if (firstPart && plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null)
            {
                pagination.AddPageDataRow(plan.DataRow);
            }

            firstPart = false;
            segmentStart = segmentEnd;
            if (segmentStart < totalHeight - .0001) BeginBreakContinuation(plan, pagination, options);
        }
        return true;
    }

    /// <summary>进入 Band 续页并恢复活动分组头；同一数据记录只在首段计入页级汇总。</summary>
    private void BeginBreakContinuation(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options)
    {
        pagination.BeginNewPage(_componentLayoutFactory, options);
        LayoutRepeatedGroupHeaders(plan, pagination, options);
    }

    /// <summary>无端饰的零宽竖线可以沿分页切点分段，带线帽的直线仍作为完整图形保留。</summary>
    /// <param name="component">已经按物理端点归正的布局组件。</param>
    /// <returns>当前组件能否裁成贯穿本段的竖线。</returns>
    private static bool IsSplittableVerticalLine(LayoutComponent component)
        => component.Bounds.Width == 0 && component.Bounds.Height > 0
            && component.Content is LineLayoutContent { StartCap.Style: LineCapStyle.None, EndCap.Style: LineCapStyle.None };

    /// <summary>跨页的空白答题区若本页还能容纳一整行，则在题目所在页保留唯一输入框。续页不重复创建同名字段。</summary>
    private static bool FitsBlankEntry(LayoutComponent component, double available)
        => component.Editable && component.Content is TextLayoutContent { Text.Length: 0 } text
            && available >= GetTextLineHeight(component, text) + (text.Padding?.Top ?? 0) + (text.Padding?.Bottom ?? 0);

    /// <summary>把候选切点收敛到不可拆组件顶部、文本完整视觉行或富文本安全块边界。</summary>
    private static double FindSafeBandBreak(IReadOnlyList<LayoutComponent> components, double bandTop, double start, double candidateEnd, bool pageHasBody)
    {
        double end = candidateEnd;
        foreach (LayoutComponent component in components)
        {
            double top = component.Bounds.Top - bandTop;
            double bottom = component.Bounds.Bottom - bandTop;
            if (top >= end || bottom <= end || IsSplittableVerticalLine(component)) continue;
            if (FitsBlankEntry(component, end - top)) continue;
            if (component.CanBreak && component.Content is TextLayoutContent text)
            {
                double lineHeight = GetTextLineHeight(component, text);
                double textTop = top + (text.Padding?.Top ?? 0);
                double alignedEnd = textTop + Math.Floor(Math.Max(0, end - textTop) / lineHeight) * lineHeight;
                if (alignedEnd > Math.Max(start, textTop) + .0001) end = Math.Min(end, alignedEnd);
                else if (top > start + .0001) end = Math.Min(end, top);
                else if (pageHasBody) end = start;
                continue;
            }
            if (component.CanBreak && component.Content is RichTextLayoutContent richText
                && TryAlignRichTextBreak(component, richText, top, start, end, pageHasBody, out double richTextEnd))
            {
                end = Math.Min(end, richTextEnd);
                continue;
            }

            if (top > start + .0001) end = Math.Min(end, top);
            else if (pageHasBody) end = start;
            else end = Math.Max(end, bottom);
        }
        return end;
    }

    /// <summary>在空白正文页仍无法容纳对象时，选择能完整包含当前不可拆对象的强制切点。</summary>
    private static double FindForcedBandBreak(IReadOnlyList<LayoutComponent> components, double bandTop, double start, double totalHeight)
    {
        LayoutComponent? current = components
            .Where(component => component.Bounds.Bottom - bandTop > start + .0001 && !IsSplittableVerticalLine(component))
            .OrderBy(component => Math.Max(start, component.Bounds.Top - bandTop))
            .FirstOrDefault();
        return current is null ? totalHeight : Math.Min(totalHeight, Math.Max(start + .0001, current.Bounds.Bottom - bandTop));
    }

    /// <summary>创建指定 Band 纵向区间中的组件副本；可拆文本与富文本只保留完整安全片段。</summary>
    private static List<LayoutComponent> CreateBandBreakComponents(IReadOnlyList<LayoutComponent> sources, double bandTop, double targetTop, double start, double end)
    {
        List<LayoutComponent> result = [];
        foreach (LayoutComponent source in sources)
        {
            double top = source.Bounds.Top - bandTop;
            double bottom = source.Bounds.Bottom - bandTop;
            // 零高横线没有可相交的面积。切点上的线归前一段，带首的线只归第一段。
            if (source.Content is LineLayoutContent && source.Bounds.Height == 0)
            {
                if ((start == 0 ? top >= -.0001 : top > start + .0001) && top <= end + .0001)
                    result.Add(source.CopyAt(source.Bounds with { Top = targetTop + top - start }));
                continue;
            }
            if (bottom <= start + .0001 || top >= end - .0001) continue;
            if (FitsBlankEntry(source, end - top))
            {
                if (top >= start - .0001)
                    result.Add(source.CopyAt(source.Bounds with
                    {
                        Top = targetTop + top - start,
                        Height = Math.Min(bottom, end) - top,
                    }));
            }
            else if (IsSplittableVerticalLine(source))
            {
                double segmentTop = Math.Max(start, top);
                result.Add(source.CopyAt(source.Bounds with
                {
                    Top = targetTop + segmentTop - start,
                    Height = Math.Min(end, bottom) - segmentTop,
                }));
            }
            else if (source.CanBreak && source.Content is TextLayoutContent text)
            {
                LayoutComponent? textPart = CreateTextBreakComponent(source, text, top, targetTop, start, end);
                if (textPart is not null) result.Add(textPart);
            }
            else if (source.CanBreak && source.Content is RichTextLayoutContent richText)
            {
                LayoutComponent? richTextPart = CreateRichTextBreakComponent(source, richText, top, targetTop, start, end);
                if (richTextPart is not null) result.Add(richTextPart);
                else if (top >= start - .0001 && bottom <= end + .0001)
                {
                    // 非法或不具备安全块边界的 HTML 必须回退为整块，不能因 CanBreak 被静默丢弃。
                    result.Add(source.CopyAt(source.Bounds with { Top = targetTop + top - start }));
                }
            }
            else if (top >= start - .0001 && bottom <= end + .0001)
            {
                result.Add(source.CopyAt(source.Bounds with { Top = targetTop + top - start }));
            }
        }
        return result;
    }

    /// <summary>按统一换行器选择当前分页段包含的文字行，并生成独立文本布局组件。</summary>
    private static LayoutComponent? CreateTextBreakComponent(LayoutComponent source, TextLayoutContent content, double componentTop, double targetTop, double start, double end)
    {
        double lineHeight = GetTextLineHeight(source, content);
        var padding = ReportPaddingGeometry.Copy(content.Padding);
        double width = padding is null ? source.Bounds.Width : ReportPaddingGeometry.ContentBounds(source.Bounds, padding, 1).Width;
        // 首段的上留白反映在片段坐标中，续页不再次消耗上、下留白。
        if (padding is not null)
        {
            componentTop += padding.Top;
            padding.Top = padding.Bottom = 0;
        }
        IReadOnlyList<string> lines = content.MeasuredLines ?? TextLayoutLineBreaker.BreakLines(content.Text, width, source.FontSize ?? 10, content.WordWrap);
        int firstLine = Math.Max(0, (int)Math.Ceiling((start - componentTop) / lineHeight - .0001));
        int lastLine = Math.Min(lines.Count, (int)Math.Floor((end - componentTop) / lineHeight + .0001));
        if (lastLine <= firstLine) return null;
        double lineTop = componentTop + firstLine * lineHeight;
        TextLayoutContent partContent = new()
        {
            Text = string.Join("\n", lines.Skip(firstLine).Take(lastLine - firstLine)),
            PreserveText = true,
            Padding = padding,
            WordWrap = false,
            Underline = content.Underline,
            UseLegacyFontMetrics = content.UseLegacyFontMetrics,
            RightToLeft = content.RightToLeft,
            HorizontalAlignment = content.HorizontalAlignment,
            VerticalAlignment = TextVerticalAlignment.Top,
            Angle = content.Angle,
            Trimming = content.Trimming,
            LineHeight = content.LineHeight,
            FixedLineHeight = content.FixedLineHeight,
            UseFontMetricsLineHeight = content.UseFontMetricsLineHeight,
        };
        return source.CopyAt(new LayoutRectangle(source.Bounds.Left, targetTop + lineTop - start, source.Bounds.Width, (lastLine - firstLine) * lineHeight), partContent);
    }

    /// <summary>计算文本布局实际毫米行高。</summary>
    private static double GetTextLineHeight(LayoutComponent component, TextLayoutContent content) => content.FixedLineHeight > 0 ? content.FixedLineHeight : Math.Max(1, component.FontSize ?? 10)
        * .3527777778 * (content.LineHeight > 0 ? content.LineHeight : 1.2);

    /// <summary>把富文本候选切点对齐到纯文本视觉行或完整 HTML 顶层块的底部。</summary>
    private static bool TryAlignRichTextBreak(LayoutComponent component, RichTextLayoutContent content, double componentTop, double start, double candidateEnd, bool pageHasBody, out double alignedEnd)
    {
        IReadOnlyList<RichTextLayoutFragment> fragments = GetRichTextFragments(component, content);
        if (fragments.Count == 0)
        {
            alignedEnd = candidateEnd;
            return false;
        }

        double localStart = Math.Max(0, start - componentTop);
        double localCandidateEnd = candidateEnd - componentTop;
        RichTextLayoutFragment? fragmentAtCandidate = fragments.FirstOrDefault(fragment => fragment.Top < localCandidateEnd - .0001 && fragment.Bottom > localCandidateEnd + .0001);
        if (fragmentAtCandidate is null)
        {
            alignedEnd = candidateEnd;
            return true;
        }

        double safeBottom = fragments.Where(fragment => fragment.Bottom <= localCandidateEnd + .0001 && fragment.Bottom > localStart + .0001)
            .Select(fragment => fragment.Bottom)
            .DefaultIfEmpty(double.NaN)
            .Max();
        alignedEnd = double.IsNaN(safeBottom) ? (pageHasBody ? start : componentTop + fragmentAtCandidate.Bottom) : componentTop + safeBottom;
        return true;
    }

    /// <summary>生成当前分页区间覆盖的富文本片段，并保持每个 HTML 块标签闭合。</summary>
    private static LayoutComponent? CreateRichTextBreakComponent(LayoutComponent source, RichTextLayoutContent content, double componentTop, double targetTop, double start, double end)
    {
        IReadOnlyList<RichTextLayoutFragment> fragments = GetRichTextFragments(source, content);
        if (fragments.Count == 0) return null;
        double localStart = Math.Max(0, start - componentTop);
        double localEnd = end - componentTop;
        RichTextLayoutFragment[] selected = fragments
            .Where(fragment => fragment.Top >= localStart - .0001 && fragment.Bottom <= localEnd + .0001)
            .ToArray();
        if (selected.Length == 0) return null;
        double firstTop = componentTop + selected[0].Top;
        double height = selected.Sum(fragment => fragment.Height);
        bool measured = content.MeasuredLines is not null;
        RichTextLayoutContent partContent = new()
        {
            Content = measured ? content.Content : content.IsHtml ? string.Concat(selected.Select(fragment => fragment.Content)) : string.Join("\n", selected.Select(fragment => fragment.Content)),
            MeasuredLines = measured ? selected.SelectMany(fragment => fragment.MeasuredLines ?? []).Select(line => line.Clone()).ToList() : null,
            IsHtml = content.IsHtml,
            // 实测快照按独立样式行绘制；旧回退路径仍为安全纯文本，不能重解析完整RTF。
            IsRtf = measured && content.IsRtf,
            OldBreakStyle = content.OldBreakStyle,
            ConvertRichText = content.ConvertRichText,
            KeepExpressionFormat = content.KeepExpressionFormat,
            PicturesInParagraph = content.PicturesInParagraph,
        };
        return source.CopyAt(new LayoutRectangle(source.Bounds.Left, targetTop + firstTop - start, source.Bounds.Width, height), partContent);
    }

    /// <summary>按组件最终字体和宽度获取稳定的富文本安全片段。</summary>
    private static IReadOnlyList<RichTextLayoutFragment> GetRichTextFragments(LayoutComponent component, RichTextLayoutContent content)
    {
        if (content.MeasuredLines is not null) return RichTextLayoutFragmenter.CreateMeasuredFragments(content, component.Bounds.Height);
        double fontSize = component.FontSize ?? 10;
        double lineHeight = Math.Max(1, fontSize) * .3527777778 * 1.2;
        return RichTextLayoutFragmenter.CreateFragments(content, component.Bounds.Width, fontSize, lineHeight);
    }

    /// <summary>把一条主记录及其递归从记录作为整体放入横向栏位，块结束后再决定换栏或换行。</summary>
    private void LayoutAcrossThenDownBand(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options, AcrossThenDownLayoutState state)
    {
        ReportBand ownerBand = plan.ColumnOwnerBand!;
        if (plan.IsColumnBlockStart)
        {
            double blockHeight = MeasureColumnBlockHeight(plan, options);
            if (plan.ColumnIndex == 0 || !state.IsFor(ownerBand)) state.BeginRow(ownerBand, pagination.CursorY, plan.ColumnIndex);
            else { state.MoveToColumn(plan.ColumnIndex); pagination.CursorY = state.StartY; }
            if (state.StartY + blockHeight > pagination.ContentBottom && pagination.HasBodyContent)
            {
                pagination.BeginNewPage(_componentLayoutFactory, options);
                LayoutRepeatedGroupHeaders(plan, pagination, options);
                // 原计划位于右栏但整块无法装入当前页时，新页必须从第一栏开始，不能留下空白左栏。
                state.BeginRow(ownerBand, pagination.CursorY);
            }
        }

        LayoutBand layoutBand = CreateLayoutBand(plan.Band, pagination, options);
        ApplyColumnPlacement(plan, pagination, layoutBand, state.ColumnIndex);
        if (TryLayoutPagedTable(
                plan,
                layoutBand,
                pagination,
                options,
                advanceContainer: () =>
                {
                    pagination.BeginNewPage(_componentLayoutFactory, options);
                    LayoutRepeatedGroupHeaders(plan, pagination, options);
                    state.BeginRow(ownerBand, pagination.CursorY);
                },
                resolveBandLeft: () => GetColumnLeft(plan, pagination, state.ColumnIndex),
                containerHasContent: () => state.BandsInColumn > 0,
                recordPartBottom: state.AddBand))
        {
            CompleteAcrossColumnBlock(plan, pagination, state);
            return;
        }
        pagination.AddBand(plan.Band, layoutBand, plan);
        pagination.CursorY = layoutBand.Bounds.Bottom;
        state.AddBand(layoutBand.Bounds.Bottom);
        if (plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null) pagination.AddPageDataRow(plan.DataRow);
        CompleteAcrossColumnBlock(plan, pagination, state);
    }

    /// <summary>
    /// 按先纵后横顺序布局连续 DataBand：当前栏到达内容底部后切换右栏，最后一栏填满后分页。
    /// </summary>
    private void LayoutDownThenAcrossBand(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options, DownThenAcrossLayoutState state)
    {
        ReportBand ownerBand = plan.ColumnOwnerBand!;
        if (!state.IsFor(ownerBand)) state.Begin(ownerBand, pagination.CursorY);
        if (plan.IsColumnBlockStart && pagination.CursorY + MeasureColumnBlockHeight(plan, options) > pagination.ContentBottom && state.RowsInColumn > 0)
        {
            if (state.ColumnIndex + 1 < plan.ColumnCount)
            {
                state.MoveToNextColumn();
                pagination.CursorY = state.StartY;
            }
            else
            {
                pagination.BeginNewPage(_componentLayoutFactory, options);
                LayoutRepeatedGroupHeaders(plan, pagination, options);
                state.BeginNewPage(pagination.CursorY);
            }
        }

        LayoutBand layoutBand = CreateLayoutBand(plan.Band, pagination, options);
        ApplyColumnPlacement(plan, pagination, layoutBand, state.ColumnIndex);
        if (TryLayoutPagedTable(
                plan,
                layoutBand,
                pagination,
                options,
                advanceContainer: () =>
                {
                    if (state.ColumnIndex + 1 < plan.ColumnCount)
                    {
                        state.MoveToNextColumn();
                        pagination.CursorY = state.StartY;
                    }
                    else
                    {
                        pagination.BeginNewPage(_componentLayoutFactory, options);
                        LayoutRepeatedGroupHeaders(plan, pagination, options);
                        state.BeginNewPage(pagination.CursorY);
                    }
                },
                resolveBandLeft: () => GetColumnLeft(plan, pagination, state.ColumnIndex),
                containerHasContent: () => state.RowsInColumn > 0,
                recordPartBottom: state.AddRow))
        {
            CompleteDownColumnSequence(plan, pagination, state);
            return;
        }
        pagination.AddBand(plan.Band, layoutBand, plan);
        pagination.CursorY = layoutBand.Bounds.Bottom;
        state.AddRow(layoutBand.Bounds.Bottom);
        if (plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null) pagination.AddPageDataRow(plan.DataRow);
        CompleteDownColumnSequence(plan, pagination, state);
    }

    /// <summary>在主从块末尾收束横向列行；未结束时保持当前栏纵坐标供后续从 Band 使用。</summary>
    private static void CompleteAcrossColumnBlock(BandLayoutPlan plan, BandPaginationContext pagination, AcrossThenDownLayoutState state)
    {
        if (!plan.IsColumnBlockEnd) return;
        if (plan.IsColumnRowEnd)
        {
            pagination.CursorY = state.MaximumBottom;
            state.Reset();
        }
        else
        {
            pagination.CursorY = state.StartY;
        }
    }

    /// <summary>在连续纵向列流结束时，把后续内容移动到当前页所有栏位的最大底部。</summary>
    private static void CompleteDownColumnSequence(BandLayoutPlan plan, BandPaginationContext pagination, DownThenAcrossLayoutState state)
    {
        if (!plan.IsColumnSequenceEnd) return;
        pagination.CursorY = state.MaximumBottom;
        state.Reset();
    }

    /// <summary>独立表格与矩阵共享完整列面板，按准备结果指定的二维顺序分页。</summary>
    private bool TryLayoutHorizontalMatrix(BandLayoutPlan plan, LayoutBand sourceBand, BandPaginationContext pagination, ReportLayoutOptions options)
    {
        LayoutComponent? source = sourceBand.Components.FirstOrDefault(component => component.IsVisible && component.Content is TableLayoutContent { HorizontalPagination: true });
        if (source?.Content is not TableLayoutContent table) return false;
        if (pagination.UnlimitedWidth && !HasTableColumnBreaks(table)) return false;
        double available = pagination.ContentWidth - Math.Max(0, source.Bounds.Left - pagination.ContentLeft);
        if (source.Bounds.Width <= available + .000001 && !HasTableColumnBreaks(table)) return false;
        // 贴底布局不能绕过横向溢出检查；未实现的组合应明确报错，不能静默裁掉右侧数值。
        if (plan.Band.PrintOnBottom)
            throw new ReportLayoutException("Table/Matrix横向分页与PrintOnBottom贴底组合尚未实现，请使用普通独立报表带。");
        bool leadingMatrixControls = table.IsMatrix && sourceBand.Components.Count > 1 &&
            plan.Band.Components.OfType<MatrixObject>().Any(matrix => matrix.Name == source.SourceName && matrix.Advanced is not null) &&
            sourceBand.Components.All(item => item == source || item.Bounds.Bottom <= source.Bounds.Top &&
                (item.ComponentKind == nameof(TextObject) || IsAdvancedHeadingButton(plan, item)));
        if (sourceBand.Components.Count != 1 && !leadingMatrixControls && (!table.HasDynamicColumns
            || table.HorizontalPageOrder != ReportTablePageOrder.AcrossThenDown
            || sourceBand.Components.Any(item => item != source && (item.ComponentKind != nameof(TextObject)
                || item.Bounds.Bottom > source.Bounds.Top + .000001))))
            throw new ReportLayoutException("横向分页Table/Matrix必须使用独立报表带，混合组件归属尚未实现。");
        IReadOnlyList<TableLayoutContent> panels = table.IsMatrix
            ? MatrixHorizontalPaginator.Split(table, source.Bounds.Width, available, options.RuntimeCancellationToken)
            : MatrixHorizontalPaginator.Split(table, source.Bounds.Width, new TablePanelWidths(available,
                table.HorizontalPageOrder == ReportTablePageOrder.Wrapped ? available : pagination.ContentWidth), options.RuntimeCancellationToken);
        if (table.HorizontalPageOrder == ReportTablePageOrder.AcrossThenDown)
            return LayoutTableAcrossThenDown((plan, sourceBand, source, panels), pagination, options);
        double offsetTop = source.Bounds.Top - sourceBand.Bounds.Top;
        for (int index = 0; index < panels.Count; index++)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            TableLayoutContent panel = panels[index];
            double height = panel.Rows.Sum(row => Math.Max(0, row.Height));
            bool wrap = table.HorizontalPageOrder == ReportTablePageOrder.Wrapped && (!table.IsMatrix || table.HasDynamicColumns);
            if (index > 0)
            {
                // 只有整个面板能留在当前页时才增加间隔，换页后从新页正文顶部开始。
                if (wrap && pagination.CursorY + table.WrappedGap + height <= pagination.ContentBottom + .000001)
                    offsetTop = table.WrappedGap;
                else
                {
                    AdvanceTableContainer(plan, pagination, options, null);
                    if (wrap) offsetTop = 0;
                }
            }
            double panelLeft = !table.IsMatrix && index > 0 && !wrap ? pagination.ContentLeft : source.Bounds.Left;
            // 面板已具备完整的行列快照，直接绑定，避免为每个面板额外复制原表的全部列。
            LayoutComponent component = source.CopyAt(
                new LayoutRectangle(panelLeft, pagination.CursorY + offsetTop, panel.ColumnWidths.Sum(), height), panel);
            LayoutBand band = new() { SourceName = sourceBand.SourceName, Kind = sourceBand.Kind,
                Bounds = sourceBand.Bounds with { Top = pagination.CursorY, Height = offsetTop + height }, Components = [component] };
            if (leadingMatrixControls && index == 0)
                band.Components.AddRange(sourceBand.Components.Where(item => item != source)
                    .Select(item => RelocateComponent(item, sourceBand.Bounds.Top, pagination.CursorY, 0)));
            if (!TryLayoutPagedTable(plan, band, pagination, options))
            {
                if (panel.SplitRowSpans)
                {
                    component = CloneTableComponent(component, component.Bounds.Left, component.Bounds.Top,
                        panel.Rows.Select(row => CloneHorizontalTableRow(row, options.RuntimeCancellationToken)).ToList(), height);
                    band.Components[0] = component;
                }
                pagination.AddBand(plan.Band, band, plan);
                pagination.CursorY += band.Bounds.Height;
                if (plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null) pagination.AddPageDataRow(plan.DataRow);
            }
        }
        return true;
    }

    /// <summary>只将同带高级矩阵显式引用的独立单格排序按钮视为附属标题，不将其他表格降为辅助组件。</summary>
    /// <param name="plan">当前报表带及关联的设计对象。</param>
    /// <param name="item">待检查的实际组件快照。</param>
    /// <returns>仅当名称、尺寸结构和引用关系一致时返回真。</returns>
    private static bool IsAdvancedHeadingButton(BandLayoutPlan plan, LayoutComponent item) =>
        item.Content is TableLayoutContent { IsMatrix: false, Rows: [{ Cells.Count: 1 }] }
        && plan.Band.Components.OfType<MatrixObject>().Any(matrix => matrix.Advanced is { AllowSort: true, SortButtonName: { Length: > 0 } name }
            && name == item.SourceName);

    /// <summary>纵向分页单表格及上下方辅助组件；横跨表格行区的组件不做推断性拆分。</summary>
    private bool TryLayoutPagedTable(
        BandLayoutPlan plan,
        LayoutBand sourceBand,
        BandPaginationContext pagination,
        ReportLayoutOptions options,
        Action? advanceContainer = null,
        Func<double>? resolveBandLeft = null,
        Func<bool>? containerHasContent = null,
        Action<double>? recordPartBottom = null)
    {
        List<LayoutComponent> tableComponents = sourceBand.Components
            .Where(component => component.Content is TableLayoutContent && !IsAdvancedHeadingButton(plan, component))
            .ToList();
        if (advanceContainer is not null && tableComponents.Any(component => component.Content is TableLayoutContent { HorizontalPagination: true }
            && (component.Bounds.Width > sourceBand.Bounds.Width + .000001 || HasTableColumnBreaks((TableLayoutContent)component.Content!))))
            throw new ReportLayoutException("Table/Matrix横向分页与DataBand分栏组合尚未实现，请使用独立单栏报表带。");
        bool hasDirectives = tableComponents.Any(component => HasTableRowDirectives((TableLayoutContent)component.Content!));
        if (hasDirectives && tableComponents.Count != 1)
            throw new ReportLayoutException("行分页指令与同带多个表格的组合尚未实现，请使用独立报表带。");
        if ((!hasDirectives && sourceBand.Bounds.Bottom <= pagination.ContentBottom) || tableComponents.Count != 1)
        {
            return false;
        }

        LayoutComponent sourceTable = tableComponents[0];
        TableLayoutContent table = (TableLayoutContent)sourceTable.Content!;
        if (table.Rows.Count == 0)
        {
            return false;
        }

        List<LayoutComponent> leadingComponents = sourceBand.Components
            .Where(component => component != sourceTable && component.Bounds.Bottom <= sourceTable.Bounds.Top)
            .ToList();
        List<LayoutComponent> trailingComponents = sourceBand.Components
            .Where(component => component != sourceTable && component.Bounds.Top >= sourceTable.Bounds.Bottom)
            .ToList();
        if (leadingComponents.Count + trailingComponents.Count != sourceBand.Components.Count - 1)
        {
            if (hasDirectives) throw new ReportLayoutException("行分页指令与横跨表格区域的辅助组件组合尚未实现，请移开重叠组件。");
            // 横跨表格行区域的组件无法安全归属到某一分页段，保留原来的整 Band 分页行为。
            return false;
        }

        double firstTableTop = sourceTable.Bounds.Top - sourceBand.Bounds.Top;
        double trailingExtent = trailingComponents.Count == 0
            ? 0
            : trailingComponents.Max(component => component.Bounds.Bottom - sourceTable.Bounds.Bottom);
        int headerCount = table.RepeatHeader ? Math.Clamp(table.HeaderRowCount, 0, table.Rows.Count) : 0;
        TableLayoutRow[] headers = table.Rows.Take(headerCount).ToArray();
        TableRowSpanPageSlicer? spanSlicer = CreateTableRowSpanSlicer(sourceTable, options);
        bool hasMatrixParents = table.Rows.Any(row => row.Cells.Any(cell => cell.MatrixParentHeader && cell.RowSpan > 1));
        TableRowSpanBreakMode spanMode = table.SplitRowSpans ? TableRowSpanBreakMode.All : TableRowSpanBreakMode.Atomic;
        int rowIndex = 0;
        bool firstPart = true;

        while (rowIndex < table.Rows.Count)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            int partStart = rowIndex;
            double tableTop = firstPart ? firstTableTop : 0;
            List<TableLayoutRow> rows = [];
            double rowsHeight = 0;
            if (!firstPart && headerCount > 0)
            {
                rows.AddRange(headers);
                rowsHeight += headers.Sum(header => Math.Max(0, header.Height));
            }

            double availableHeight = pagination.ContentBottom - pagination.CursorY - tableTop;
            bool hasContainerContent = containerHasContent?.Invoke() ?? pagination.HasBodyContent;
            while (rowIndex < table.Rows.Count)
            {
                if (rowIndex > partStart && table.Rows[rowIndex].PageBreak) break;
                // 默认首段表头伴随首明细；首明细显式换页时由统一入口允许只输出完整表头。
                int blockEnd = GetMergedRowBlockEnd(table.Rows, rowIndex,
                    GetFirstTableBlockMinimum(table, rowIndex, headerCount), spanMode);
                double blockHeight = GetRowsHeight(table.Rows, rowIndex, blockEnd);
                double endReserve = blockEnd == table.Rows.Count - 1 ? trailingExtent : 0;
                double freshCapacity = pagination.ContentBottom - pagination.ContentTop
                    - plan.RepeatGroupHeaders.Sum(header => Math.Max(0, header.Height))
                    - (rowIndex == 0 ? Math.Max(0, firstTableTop) : headers.Sum(header => Math.Max(0, header.Height)));
                if (hasMatrixParents && blockHeight + endReserve > freshCapacity + .000001)
                {
                    // 只有超过新页容量的父标题组才拆开，能放下的短组仍整体换页。
                    // 普通RowSpan继续扩展原子块；续页重复由切片器恢复，不重算数值。
                    blockEnd = GetMergedRowBlockEnd(table.Rows, rowIndex,
                        GetFirstTableBlockMinimum(table, rowIndex, headerCount), TableRowSpanBreakMode.MatrixParents);
                    blockHeight = GetRowsHeight(table.Rows, rowIndex, blockEnd);
                    endReserve = blockEnd == table.Rows.Count - 1 ? trailingExtent : 0;
                }
                // 无父标题合并的Matrix也不能靠整块越界来绕过表头/页脚容量限制。
                if (table.VerticalPagination && (hasDirectives || table.IsMatrix || spanSlicer is not null || headerCount > 1) && blockHeight + endReserve > freshCapacity + .000001)
                    throw new ReportLayoutException(table.IsMatrix ? "Matrix续页区域放不下完整表头及至少一行明细，请增大纸面或减小行高。" : "表格续页区域放不下完整表头及至少一行明细，请增大纸面或减小行高。");
                if (table.VerticalPagination && (rows.Count > 0 || hasContainerContent) && rowsHeight + blockHeight + endReserve > availableHeight)
                {
                    break;
                }

                // RowSpan与有效KeepRows属于同一原子块，切点不能落在合并单元格或保留组内部。
                for (int index = rowIndex; index <= blockEnd; index++)
                {
                    rows.Add(table.Rows[index]);
                }

                rowsHeight += blockHeight;
                rowIndex = blockEnd + 1;
            }

            bool containsOnlyRepeatedHeader = !firstPart && headerCount > 0 && rows.Count == headerCount;
            if ((rows.Count == 0 || containsOnlyRepeatedHeader) && hasContainerContent)
            {
                AdvanceTableContainer(plan, pagination, options, advanceContainer);
                continue;
            }

            if (rows.Count == 0 || containsOnlyRepeatedHeader)
            {
                // 可用页面仍放不下原子块时，允许整块越过内容区底部，但绝不切开它。
                int blockEnd = GetMergedRowBlockEnd(table.Rows, rowIndex,
                    GetFirstTableBlockMinimum(table, rowIndex, headerCount), spanMode);
                for (int index = rowIndex; index <= blockEnd; index++)
                {
                    rows.Add(table.Rows[index]);
                }

                rowsHeight += GetRowsHeight(table.Rows, rowIndex, blockEnd);
                rowIndex = blockEnd + 1;
            }

            bool lastPart = rowIndex >= table.Rows.Count;
            if (spanSlicer is not null)
            {
                var sliced = spanSlicer.Slice(partStart, rowIndex);
                rows = firstPart ? sliced : headers.Select(row => CloneHorizontalTableRow(row, options.RuntimeCancellationToken)).Concat(sliced).ToList();
            }
            else if (table.SplitRowSpans)
                rows = rows.Select(row => CloneHorizontalTableRow(row, options.RuntimeCancellationToken)).ToList();
            double bandLeft = resolveBandLeft?.Invoke() ?? sourceBand.Bounds.Left;
            double horizontalOffset = bandLeft - sourceBand.Bounds.Left;
            List<LayoutComponent> partComponents = [];
            if (firstPart)
            {
                partComponents.AddRange(leadingComponents.Select(component => RelocateComponent(component, sourceBand.Bounds.Top, pagination.CursorY, horizontalOffset)));
            }

            LayoutComponent tableComponent = CloneTableComponent(sourceTable, sourceTable.Bounds.Left + horizontalOffset, pagination.CursorY + tableTop, rows, rowsHeight);
            partComponents.Add(tableComponent);
            if (lastPart)
            {
                double originalTableBottom = sourceTable.Bounds.Bottom;
                double newTableBottom = tableComponent.Bounds.Bottom;
                partComponents.AddRange(trailingComponents.Select(component => RelocateComponent(component, originalTableBottom, newTableBottom, horizontalOffset)));
            }

            double bandHeight = partComponents.Max(component => component.Bounds.Bottom) - pagination.CursorY;
            pagination.AddBand(plan.Band, new LayoutBand
            {
                SourceName = sourceBand.SourceName,
                Kind = sourceBand.Kind,
                Bounds = new LayoutRectangle(bandLeft, pagination.CursorY, sourceBand.Bounds.Width, bandHeight),
                Components = partComponents,
            }, plan);
            pagination.CursorY += bandHeight;
            recordPartBottom?.Invoke(pagination.CursorY);

            if (firstPart && plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null)
            {
                pagination.AddPageDataRow(plan.DataRow);
            }

            firstPart = false;
            if (!lastPart)
            {
                AdvanceTableContainer(plan, pagination, options, advanceContainer);
            }
        }

        return true;
    }

    /// <summary>切换表格分页容器；普通布局进入新页，分栏布局由调用方决定换栏或换页。</summary>
    private void AdvanceTableContainer(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options, Action? advanceContainer)
    {
        if (advanceContainer is not null)
        {
            advanceContainer();
            return;
        }
        pagination.BeginNewPage(_componentLayoutFactory, options);
        LayoutRepeatedGroupHeaders(plan, pagination, options);
    }

    /// <summary>
    /// 计算从指定行开始、受RowSpan及有效KeepRows关联的完整行块末尾。
    /// 计算会继续吸收块内跨行单元格与有效保留组；组内嵌套保留已在快照物化时消除。
    /// MatrixParents仅放开超高父标题，All用于普通可拆表；KeepRows不会被任一种跨度模式放开。
    /// </summary>
    private static int GetMergedRowBlockEnd(IReadOnlyList<TableLayoutRow> rows, int startIndex, int minimumEnd = -1, TableRowSpanBreakMode mode = TableRowSpanBreakMode.Atomic)
    {
        int blockEnd = Math.Min(rows.Count - 1, Math.Max(startIndex, minimumEnd));
        for (int index = startIndex; index <= blockEnd && index < rows.Count; index++)
        {
            int rowSpan = rows[index].Cells
                .Where(cell => mode != TableRowSpanBreakMode.All && (mode != TableRowSpanBreakMode.MatrixParents || !cell.MatrixParentHeader))
                .Select(cell => Math.Max(1, cell.RowSpan)).DefaultIfEmpty(1).Max();
            blockEnd = Math.Min(rows.Count - 1, Math.Max(blockEnd, index + Math.Max(rowSpan, rows[index].KeepRows) - 1));
        }

        return blockEnd;
    }

    /// <summary>无强制换页时表头与首明细一起放；显式在首明细前换页时允许先输出完整表头。</summary>
    private static int GetFirstTableBlockMinimum(TableLayoutContent table, int start, int headerCount)
        => start == 0 && headerCount > 0
            ? Math.Min(headerCount < table.Rows.Count && table.Rows[headerCount].PageBreak ? headerCount - 1 : headerCount, table.Rows.Count - 1)
            : start;

    /// <summary>指令存在时即使整表能放下也必须进入分页管线，不能仅按Bounds短路。</summary>
    private static bool HasTableRowDirectives(TableLayoutContent table) => table.Rows.Any(row => row.PageBreak || row.KeepRows > 1);

    /// <summary>忽略全表首列标志；其余显式切点即使全表宽度能放下也必须执行。</summary>
    private static bool HasTableColumnBreaks(TableLayoutContent table) => table.ColumnPagination.Skip(1).Any(column => column.PageBreak);

    /// <summary>共享合并格切片器入口：普通可拆表接续正文，Matrix只对生成的父标题重复全文。</summary>
    private static TableRowSpanPageSlicer? CreateTableRowSpanSlicer(LayoutComponent component, ReportLayoutOptions options)
    {
        var table = (TableLayoutContent)component.Content!;
        bool ordinary = table.SplitRowSpans && !table.IsMatrix;
        return table.Rows.Any(row => row.Cells.Any(cell => cell.RowSpan > 1 && (ordinary || cell.MatrixParentHeader)))
            ? new(component, options, !ordinary) : null;
    }

    private static double GetRowsHeight(IReadOnlyList<TableLayoutRow> rows, int startIndex, int endIndex)
    {
        double height = 0;
        for (int index = startIndex; index <= endIndex; index++)
        {
            height += Math.Max(0, rows[index].Height);
        }

        return height;
    }

    /// <summary>移动表格前后的组件，同时保留原边框、数值格式和输出限制。</summary>
    /// <param name="source">需要平移的组件。</param>
    /// <param name="originalAnchor">原纵向基准，单位为毫米。</param>
    /// <param name="newAnchor">分页后的纵向基准，单位为毫米。</param>
    /// <param name="horizontalOffset">横向分栏产生的毫米偏移。</param>
    /// <returns>移动后的独立布局组件。</returns>
    private static LayoutComponent RelocateComponent(LayoutComponent source, double originalAnchor, double newAnchor, double horizontalOffset = 0)
        => source.CopyAt(source.Bounds with
        {
            Left = source.Bounds.Left + horizontalOffset,
            Top = newAnchor + source.Bounds.Top - originalAnchor,
        });

    /// <summary>生成一个表格分片，复用同一份组件属性并独立保存本片的行列集合。</summary>
    /// <param name="source">已求值的表格组件。</param>
    /// <param name="left">分片左边界，单位为毫米。</param>
    /// <param name="top">分片上边界，单位为毫米。</param>
    /// <param name="rows">本片实际绘制的行。</param>
    /// <param name="height">行高合计，单位为毫米。</param>
    /// <returns>继承表头、分页策略和原始列宽的表格片段。</returns>
    private static LayoutComponent CloneTableComponent(
        LayoutComponent source, double left, double top, List<TableLayoutRow> rows, double height)
    {
        TableLayoutContent table = (TableLayoutContent)source.Content!;
        return source.CopyAt(new LayoutRectangle(left, top, source.Bounds.Width, height), new TableLayoutContent
        {
            IsMatrix = table.IsMatrix, Rows = rows, RepeatHeader = table.RepeatHeader,
            SplitRowSpans = table.SplitRowSpans, VerticalPagination = table.VerticalPagination,
            HeaderRowCount = table.HeaderRowCount, HeaderColumnCount = table.HeaderColumnCount,
            HorizontalPagination = table.HorizontalPagination, HorizontalPageOrder = table.HorizontalPageOrder,
            ColumnPagination = [.. table.ColumnPagination],
            RepeatTextAcrossHorizontalSpans = table.RepeatTextAcrossHorizontalSpans,
            ColumnWidths = [.. table.ColumnWidths], PreserveColumnWidths = table.PreserveColumnWidths,
        });
    }

    private void LayoutRepeatedGroupHeaders(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options)
    {
        ReportDataRow? previousRow = options.ExecutionContext.CurrentRow;
        string? previousSource = options.ExecutionContext.CurrentDataSourceName;
        try
        {
            if (plan.RepeatGroupHeaderContext is { } root)
            {
                options.ExecutionContext.CurrentRow = root.DataRow;
                options.ExecutionContext.CurrentDataSourceName = root.EffectiveDataSourceName;
            }
            AppendRepeatedGroupHeaders(plan, pagination, options);
        }
        finally
        {
            // 包括表达式失败在内的所有退出路径都恢复明细，避免后续正文和页尾串用根记录。
            options.ExecutionContext.CurrentRow = previousRow;
            options.ExecutionContext.CurrentDataSourceName = previousSource;
        }
    }

    /// <summary>在调用者已确定的行上下文内输出活动组头，不重新取数或改变根记录归属。</summary>
    private void AppendRepeatedGroupHeaders(BandLayoutPlan plan, BandPaginationContext pagination, ReportLayoutOptions options)
    {
        foreach (ReportBand header in plan.RepeatGroupHeaders)
        {
            if (pagination.CursorY + header.Height > pagination.ContentBottom)
            {
                break;
            }

            LayoutBand repeatedHeader = CreateLayoutBand(header, pagination, options, repeated: true);
            ReportComponentLayoutFactory.ApplyAnchorAndDock(header.Components, repeatedHeader.Components, pagination.ContentLeft, repeatedHeader.Bounds.Top,
                pagination.ContentWidth, header.Height, pagination.ContentWidth, repeatedHeader.Bounds.Height);
            ReportComponentLayoutFactory.ApplyGrowToBottom(repeatedHeader.Components, repeatedHeader.Bounds.Top, repeatedHeader.Bounds.Height);
            pagination.AddBand(header, repeatedHeader);
            pagination.CursorY += repeatedHeader.Bounds.Height;
        }
    }

    private LayoutBand CreateLayoutBand(ReportBand band, BandPaginationContext pagination, ReportLayoutOptions options, bool repeated = false)
    {
        LayoutBand layoutBand = new()
        {
            SourceName = band.Name,
            Kind = band.Kind,
            Bounds = new LayoutRectangle(pagination.ContentLeft, pagination.CursorY, pagination.ContentWidth, band.Height),
        };

        List<LayoutComponent> components = CreateBandComponents(band, pagination.CursorY, options, repeated);
        if (!repeated && !string.IsNullOrWhiteSpace(band.OutlineExpression))
            layoutBand.OutlineText = ReportComponentLayoutFactory.ResolveText(string.Empty, band.OutlineExpression, options);
        // 模板X属于带内坐标；新物理布局统一加内容区原点，各渲染器和预处理文件不再自行补偿。
        ReportComponentLayoutFactory.TranslateHorizontally(components, pagination.ContentLeft);
        double dynamicHeight = ArrangeBandHeight(band, components, pagination.CursorY);
        layoutBand.Bounds = new LayoutRectangle(pagination.ContentLeft, pagination.CursorY, pagination.ContentWidth, dynamicHeight);
        layoutBand.Components = components;
        return layoutBand;
    }

    /// <summary>在不提交布局结果的情况下，按列块内每个 Band 的独立数据上下文计算实际总高度。</summary>
    private double MeasureColumnBlockHeight(BandLayoutPlan plan, ReportLayoutOptions options)
    {
        IReadOnlyList<BandLayoutPlan>? block = plan.ColumnBlockPlans;
        if (block is null || block.Count == 0) return plan.ColumnBlockEstimatedHeight;

        return MeasureBandPlansHeight(block, options);
    }

    /// <summary>按每个计划独立的数据行、汇总范围和数据源上下文测量 Band 总高度，不提交布局结果。</summary>
    private double MeasureBandPlansHeight(IReadOnlyList<BandLayoutPlan> plans, ReportLayoutOptions options)
    {

        ReportDataRow? previousRow = options.ExecutionContext.CurrentRow;
        IReadOnlyList<ReportDataRow>? previousGroupRows = options.ExecutionContext.CurrentGroupRows;
        string? previousDataSourceName = options.ExecutionContext.CurrentDataSourceName;
        var previousHeaderCount = options.ExecutionContext.HeaderCount;
        try
        {
            double height = 0, columnHeight = 0, rowHeight = 0;
            foreach (BandLayoutPlan item in plans)
            {
                options.ExecutionContext.CurrentRow = item.DataRow;
                options.ExecutionContext.HeaderCount = item.HeaderCount;
                options.ExecutionContext.CurrentGroupRows = item.AggregateRows;
                options.ExecutionContext.CurrentDataSourceName = item.EffectiveDataSourceName;
                List<LayoutComponent> components = CreateBandComponents(item.Band, 0, options);
                double measured = ArrangeBandHeight(item.Band, components, 0);
                // 横向排栏前先累加一栏内主行和子带的高度，再取同一行各栏最大值。末行可以不足整栏。
                if (item is { ColumnCount: > 1, ColumnLayout: DataBandColumnLayout.AcrossThenDown })
                {
                    columnHeight += measured;
                    if (!item.IsColumnBlockEnd) continue;
                    rowHeight = Math.Max(rowHeight, columnHeight);
                    columnHeight = 0;
                    if (!item.IsColumnRowEnd) continue;
                }
                else height += measured;
                height += rowHeight;
                rowHeight = 0;
            }
            return height + Math.Max(rowHeight, columnHeight);
        }
        finally
        {
            options.ExecutionContext.CurrentRow = previousRow;
            options.ExecutionContext.HeaderCount = previousHeaderCount;
            options.ExecutionContext.CurrentGroupRows = previousGroupRows;
            options.ExecutionContext.CurrentDataSourceName = previousDataSourceName;
        }
    }


    /// <summary>创建指定纵坐标下的 Band 组件集合，供正式布局和预分页测量复用。</summary>
    private List<LayoutComponent> CreateBandComponents(ReportBand band, double bandTop, ReportLayoutOptions options, bool repeated = false)
    {
        List<LayoutComponent> components = band.Components
            .Select(component => _componentLayoutFactory.Create(component, bandTop, options))
            .ToList();
        // 在完成可见条件和条件样式后应用续页限制，同时保留模板与布局元素的一一对应关系。
        if (!repeated)
            for (int index = 0; index < components.Count; index++)
                if (band.Components[index].RepeatedBandOnly) components[index].IsVisible = false;
        // 预分页测量和正式布局必须使用同一位移结果，否则 KeepTogether/分栏会低估 Band 高度。
        ReportComponentLayoutFactory.ApplyShiftMode(band.Components, components);
        MatrixPlacement.FollowPrevious(band.Components, components);
        return components;
    }

    /// <summary>完成文字测量和纵向位移后确定带的占高及子页起点，供分页预估、正文和可收缩页眉共用。</summary>
    /// <param name="band">原模板的带。只有显式允许收缩时才去除设计底部留白。</param>
    /// <param name="components">仍在当前布局坐标系内的组件，已求值可见性及运行时尺寸。</param>
    /// <param name="bandTop">该带在当前坐标系内的顶部位置，单位毫米。</param>
    /// <returns>保留顶部偏移、足以容纳内容的毫米高度，空的可收缩带不占空间。</returns>
    internal static double ArrangeBandHeight(ReportBand band, IReadOnlyList<LayoutComponent> components, double bandTop)
    {
        double height = band.CanShrink ? 0 : band.Height;
        int subreportIndex = band.CanShrink ? FindSingleDataSubreport(components) : -1;
        for (int index = 0; index < components.Count; index++)
        {
            LayoutComponent component = components[index];
            // 固定最小高度模式延续原有占位规则。收缩时只计算本行实际可见的内容。
            if (band.CanShrink && !component.IsVisible) continue;
            // 可收缩带先按设计占位框测量，避免子页展开高度重复参与外层底边计算。
            double bottom = index == subreportIndex
                ? component.Bounds.Top + band.Components[index].Height
                : component.Bounds.Bottom;
            height = Math.Max(height, bottom - bandTop);
        }
        if (subreportIndex < 0) return height;
        double offset = height - band.Components[subreportIndex].Height;
        return offset + PlaceDataSubreport(components[subreportIndex], bandTop + offset);
    }

    /// <summary>把普通 Band 布局平移到当前横向栏位，并限制 Band 自身宽度。</summary>
    private static void ApplyColumnPlacement(BandLayoutPlan plan, BandPaginationContext pagination, LayoutBand layoutBand, int? columnIndex = null)
    {
        double designWidth = pagination.ContentWidth;
        double containerLeft = pagination.ContentLeft;
        if (plan.ColumnCount > 1)
        {
            double columnWidth = GetColumnWidth(plan, pagination);
            double left = GetColumnLeft(plan, pagination, columnIndex ?? plan.ColumnIndex);
            double offset = left - pagination.ContentLeft;
            designWidth = columnWidth;
            containerLeft = left;
            layoutBand.Bounds = new LayoutRectangle(left, layoutBand.Bounds.Top, columnWidth, layoutBand.Bounds.Height);
            ReportComponentLayoutFactory.TranslateHorizontally(layoutBand.Components, offset);
        }

        if (plan.HierarchyIndent > 0)
        {
            if (plan.HierarchyIndent >= layoutBand.Bounds.Width)
                throw new ReportLayoutException($"数据带 {plan.Band.Name} 的层级缩进超出当前栏宽，请减小缩进或增加可用宽度。");
            containerLeft += plan.HierarchyIndent;
            layoutBand.Bounds = layoutBand.Bounds with { Left = containerLeft, Width = layoutBand.Bounds.Width - plan.HierarchyIndent };
            ReportComponentLayoutFactory.TranslateHorizontally(layoutBand.Components, plan.HierarchyIndent);
        }
        ReportComponentLayoutFactory.ApplyAnchorAndDock(plan.Band.Components, layoutBand.Components, containerLeft, layoutBand.Bounds.Top,
            designWidth, plan.Band.Height, layoutBand.Bounds.Width, layoutBand.Bounds.Height);
        if (plan.HierarchyIndent > 0 && layoutBand.Components.Any(item => item.Bounds.Right > layoutBand.Bounds.Right + 0.001))
            throw new ReportLayoutException($"数据带 {plan.Band.Name} 的层级缩进使组件超出当前栏宽，请调整缩进或组件宽度。");
        ReportComponentLayoutFactory.ApplyGrowToBottom(layoutBand.Components, layoutBand.Bounds.Top, layoutBand.Bounds.Height);
    }

    /// <summary>计算模板显式栏宽或页面内容区均分后的实际栏宽。</summary>
    private static double GetColumnWidth(BandLayoutPlan plan, BandPaginationContext pagination) => plan.ColumnWidth > 0
        ? Math.Min(plan.ColumnWidth, pagination.ContentWidth)
        : pagination.ContentWidth / plan.ColumnCount;

    /// <summary>计算指定零基栏位在当前页面内容区中的左坐标。</summary>
    private static double GetColumnLeft(BandLayoutPlan plan, BandPaginationContext pagination, int columnIndex) =>
        pagination.ContentLeft + (plan.ColumnPositions is { Count: > 0 } positions
            ? positions[columnIndex] : Math.Max(0, columnIndex) * GetColumnWidth(plan, pagination));
}
