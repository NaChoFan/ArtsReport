using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示单个报表页面的分页状态。
/// </summary>
internal sealed class BandPaginationContext
{
    private readonly ReportPage _sourcePage;
    private readonly ReportLayoutDocument _document;
    private readonly int? _pageLimit;
    private readonly Dictionary<string, ReportStyle> _evenStyles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ReportDataRow> _pageRows = [];
    private readonly Dictionary<string, ReportDataRow> _lastRowsBySource = new(StringComparer.OrdinalIgnoreCase);
    private readonly DuplicateTextLayoutProcessor _duplicateTextProcessor = new();
    private double _pendingColumnRowHeight;
    private double _headerHeightAdjustment;
    private bool _headersWritten;
    private int _logicalPageNumber;
    private int _completedBands;

    /// <summary>
    /// 初始化 <see cref="BandPaginationContext"/> 类的新实例。
    /// </summary>
    /// <param name="sourcePage">源报表页面。</param>
    /// <param name="document">布局文档。</param>
    /// <param name="pageLimit">本布局遍的物理页上限；空值不限制。</param>
    /// <param name="styles">本次布局的命名样式，用于按实际行号解析数据带的交替填充。</param>
    public BandPaginationContext(ReportPage sourcePage, ReportLayoutDocument document, int? pageLimit = null, IReadOnlyList<ReportStyle>? styles = null)
    {
        _sourcePage = sourcePage;
        _document = document;
        _pageLimit = pageLimit;
        if (styles is not null && sourcePage.Bands.Any(band => !string.IsNullOrWhiteSpace(band.EvenStyleName)))
            foreach (ReportStyle style in styles)
                if (!string.IsNullOrWhiteSpace(style.Name)) _evenStyles.TryAdd(style.Name, style);
        if (CanAppend(sourcePage, document))
        {
            CurrentPage = document.Pages[^1];
            _completedBands = CurrentPage.Bands.Count;
            _logicalPageNumber = CurrentPage.LogicalPageNumber;
            CursorY = Math.Max(sourcePage.Settings.TopMargin, GetBodyBottom());
        }
        else
        {
            _logicalPageNumber = document.Pages.LastOrDefault()?.LogicalPageNumber + 1 ?? 1;
            CurrentPage = CreatePage(document.Pages.Count + 1, _logicalPageNumber);
            CursorY = sourcePage.Settings.TopMargin;
        }
        ContentBottom = GetContentBottom(sourcePage, _logicalPageNumber);
    }

    /// <summary>仅复用未封底、未断打、物理尺寸一致的末页。按新页的固定尾带预留空间，避免压住旧正文。</summary>
    internal static bool CanAppend(ReportPage source, ReportLayoutDocument document)
    {
        var settings = source.Settings;
        if (!source.PrintOnPreviousPage || settings.UnlimitedHeight || document.Pages.LastOrDefault() is not { } last ||
            last.ContinuationTop.HasValue || last.Width != settings.Width || last.Height != settings.Height ||
            source.Watermark?.Enabled == true || source.Bands.Any(b => b.Visible && b.Kind is
                ReportBandKind.PageHeader or ReportBandKind.ColumnHeader or ReportBandKind.Overlay) ||
            last.Bands.Any(b => b.Kind is ReportBandKind.PageFooter or ReportBandKind.ColumnFooter)) return false;
        double bottom = GetContentBottom(source, last.LogicalPageNumber);
        return last.Bands.All(b => b.Kind == ReportBandKind.Overlay || b.Bounds.Bottom < bottom);
    }

    /// <summary>
    /// 获取当前布局页面。
    /// </summary>
    public ReportLayoutPage CurrentPage { get; private set; }

    /// <summary>
    /// 获取或设置当前垂直游标位置。
    /// </summary>
    public double CursorY { get; set; }

    /// <summary>从旧纸上的绝对坐标接续。此页不生成重复页头或背景，换纸后恢复模板的页边距。</summary>
    public void StartContinuation(double top)
    {
        if (top >= ContentBottom)
            throw new ReportLayoutException("起印位置已超出纸张正文区，请调整位置或换纸。");
        CurrentPage.ContinuationTop = top;
        CursorY = top;
    }

    /// <summary>
    /// 获取页面内容区底部坐标。
    /// </summary>
    public double ContentBottom { get; private set; }

    /// <summary>
    /// 获取新页面输出全部 PageHeader 与 ColumnHeader 后的正文起点。
    /// </summary>
    public double ContentTop => _sourcePage.Settings.TopMargin + _headerHeightAdjustment + _sourcePage.Bands
        .Where(band => band.Visible && (band.Kind == ReportBandKind.ColumnHeader ||
            band.Kind == ReportBandKind.PageHeader && PageBandSelection.MatchesPage(band, _logicalPageNumber)))
        .Sum(band => band.Height);

    /// <summary>
    /// 获取页面内容区左侧坐标；启用 MirrorMargins 时偶数页自动交换左右边距。
    /// </summary>
    public double ContentLeft => _sourcePage.Settings.MirrorMargins && CurrentPage.PageNumber % 2 == 0
        ? _sourcePage.Settings.RightMargin
        : _sourcePage.Settings.LeftMargin;

    /// <summary>
    /// 获取页面内容区宽度。
    /// </summary>
    public double ContentWidth => GetContentWidth();

    /// <summary>是否按最终的横向内容边界设置本页宽度。</summary>
    public bool UnlimitedWidth => _sourcePage.Settings.UnlimitedWidth;

    /// <summary>
    /// 获取当前页是否已经包含页眉/栏头以外的正文内容，用于避免强制换页产生空白页。
    /// </summary>
    public bool HasBodyContent => CurrentPage.Bands.Any(band => band.Kind is not ReportBandKind.PageHeader
        and not ReportBandKind.ColumnHeader and not ReportBandKind.ColumnFooter
        and not ReportBandKind.PageFooter and not ReportBandKind.Overlay);

    /// <summary>
    /// 记录已经成功输出到当前页的数据行，供页脚汇总函数使用。
    /// </summary>
    /// <param name="row">当前数据带对应的数据行。</param>
    public void AddPageDataRow(ReportDataRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _pageRows.Add(row);
    }

    /// <summary>
    /// 把已经完成分页与分栏定位的 Band 写入当前物理页，并在唯一入口应用重复文本语义。
    /// </summary>
    /// <param name="sourceBand">源 Band 定义。</param>
    /// <param name="layoutBand">待写入的布局 Band。</param>
    /// <param name="plan">提供实际数据行和归属的布局计划，同一逻辑记录跨页分段时共享。固定带和重复表头为空。</param>
    public void AddBand(ReportBand sourceBand, LayoutBand layoutBand, BandLayoutPlan? plan = null)
    {
        if (CurrentPage.ContinuationTop is double start && !HasBodyContent && sourceBand.Kind == ReportBandKind.Data
            && (layoutBand.Bounds.Top < start || layoutBand.Bounds.Bottom > ContentBottom))
            throw new ReportLayoutException("首条新增明细无法在起印位置完整排放，请调整位置或换纸。");
        // 每个分页片段使用同一条逻辑记录的行号，固定带不参与交替填充。
        layoutBand.Background = sourceBand.Background;
        layoutBand.TextureFill = sourceBand.TextureFill;
        if (sourceBand.Kind == ReportBandKind.Data && plan is not null && plan.RowNumbers.Group > 0 &&
            plan.RowNumbers.Group % 2 == 0 && sourceBand.EvenStyleName is { Length: > 0 } name &&
            _evenStyles.TryGetValue(name, out var even) && even.ApplyFill)
            layoutBand.Background = even.Background;
        layoutBand.BorderColor = sourceBand.BorderColor;
        layoutBand.BorderLines = sourceBand.BorderLines;
        layoutBand.BorderWidth = sourceBand.BorderWidth;
        layoutBand.BorderStyle = sourceBand.BorderStyle;
        _duplicateTextProcessor.Process(CurrentPage, sourceBand, layoutBand, plan);
        CurrentPage.Bands.Add(layoutBand);
        // 只在真正落页后推进表游标。跨页分片也保留该行，但页级汇总仍由 AddPageDataRow 只计首段。
        if (sourceBand.Kind == ReportBandKind.Data &&
            plan is { DataRow: { } row, EffectiveDataSourceName: { Length: > 0 } source })
            _lastRowsBySource[source] = row;
    }

    /// <summary>累计同一分栏行的最大高度，并仅在该行结束时推进垂直游标。</summary>
    /// <param name="height">当前栏内容高度。</param>
    /// <param name="isRowEnd">当前栏是否为本行最后一栏。</param>
    public void AdvanceColumnRow(double height, bool isRowEnd)
    {
        _pendingColumnRowHeight = Math.Max(_pendingColumnRowHeight, height);
        if (!isRowEnd) return;
        CursorY += _pendingColumnRowHeight;
        _pendingColumnRowHeight = 0;
    }
    /// <summary>
    /// 开始新页面并追加水印、叠加层、页眉与栏头。
    /// </summary>
    public void BeginNewPage(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options, bool resetPageNumber = false)
    {
        if (CurrentPage.ContinuationTop.HasValue && !HasBodyContent)
            throw new ReportLayoutException("当前纸张剩余空间不足，请调整起印位置或换纸。");
        CompleteCurrentPage(componentLayoutFactory, options);
        // 必须先完成当前页的页脚，再停止；不能先创建一个空的超限页面或把限页伪装成Abort。
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        if (_pageLimit is int limit && _document.Pages.Count >= limit)
            throw new ReportPageLimitReachedException(_document);
        _pageRows.Clear();
        _lastRowsBySource.Clear();
        _pendingColumnRowHeight = 0;
        _logicalPageNumber = resetPageNumber ? 1 : _logicalPageNumber + 1;
        _completedBands = 0;
        CurrentPage = CreatePage(_document.Pages.Count + 1, _logicalPageNumber);
        ContentBottom = GetContentBottom(_sourcePage, _logicalPageNumber);
        _headersWritten = false;
        CursorY = _sourcePage.Settings.TopMargin;
        ApplyWatermarkIfNeeded(options);
        AddOverlayIfNeeded(componentLayoutFactory, options);
        AddHeadersIfNeeded(componentLayoutFactory, options);
    }

    /// <summary>把当前物理页的逻辑页码重置为 1，并立即同步到表达式上下文。</summary>
    public void ResetCurrentPageNumber(ReportLayoutOptions options)
    {
        SetCurrentPageNumber(1, options);
    }

    /// <summary>设置当前物理页的逻辑页码，用于分页决策改变后恢复尚未输出分组的原页编号。</summary>
    public void SetCurrentPageNumber(int pageNumber, ReportLayoutOptions options)
    {
        _logicalPageNumber = Math.Max(1, pageNumber);
        CurrentPage.LogicalPageNumber = _logicalPageNumber;
        ContentBottom = GetContentBottom(_sourcePage, _logicalPageNumber);
        SynchronizePageVariables(options);
    }

    /// <summary>
    /// 将当前页面添加到布局文档；无限高度页面会按实际内容底边动态扩展物理页高。
    /// </summary>
    public void CommitPage(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        if (UnlimitedWidth)
        {
            double right = CurrentPage.Bands.SelectMany(b => b.Components).Where(c => c.IsVisible)
                .Select(c => c.Bounds.Left + c.Bounds.Width).DefaultIfEmpty(0).Max();
            if (right > 0)
                CurrentPage.Width = right + _sourcePage.Settings.RightMargin;
        }
        if (_sourcePage.Settings.UnlimitedHeight)
        {
            double footerHeight = GetColumnFooterHeight(_sourcePage) + GetPageFooterHeight(_sourcePage, _logicalPageNumber);
            double requiredHeight = GetBodyBottom() + footerHeight + _sourcePage.Settings.BottomMargin;
            CurrentPage.Height = UnlimitedWidth && requiredHeight > 0 ? requiredHeight : Math.Max(_sourcePage.Settings.Height, requiredHeight);
        }

        CompleteCurrentPage(componentLayoutFactory, options);

        if (!_document.Pages.Contains(CurrentPage))
        {
            _document.Pages.Add(CurrentPage);
        }
    }

    /// <summary>计算并附加当前页面的水印配置。</summary>
    public void ApplyWatermarkIfNeeded(ReportLayoutOptions options)
    {
        if (_sourcePage.Watermark is not { Enabled: true } watermark) return;
        SynchronizePageVariables(options);
        string resolvedText = string.IsNullOrEmpty(watermark.Text)
            ? string.Empty
            : ReportComponentLayoutFactory.ResolveText(watermark.Text, null, options);
        CurrentPage.Watermark = new LayoutWatermark
        {
            Text = resolvedText,
            FontFamily = watermark.FontFamily,
            FontSize = watermark.FontSize,
            TextColor = watermark.TextColor,
            TextRotation = watermark.TextRotation,
            ShowTextOnTop = watermark.ShowTextOnTop,
            ImageBase64 = watermark.ImageBase64,
            ImageSize = watermark.ImageSize,
            ImageTransparency = Math.Clamp(watermark.ImageTransparency, 0, 1),
            ShowImageOnTop = watermark.ShowImageOnTop,
        };
    }

    /// <summary>每张新纸只生成一次页眉和栏头。跨页标题结束时，末页已经在换页时生成了这两类带。</summary>
    /// <param name="componentLayoutFactory">创建固定区域组件的布局工厂。</param>
    /// <param name="options">当前布局的执行上下文和表达式入口。</param>
    internal void AddHeadersIfNeeded(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        if (_headersWritten || CurrentPage.ContinuationTop.HasValue) return;
        _headersWritten = true;
        AddPageHeaders(componentLayoutFactory, options);
        AddColumnHeaders(componentLayoutFactory, options);
    }

    /// <summary>追加栏头带（每页位于 PageHeader 之后）。</summary>
    private void AddColumnHeaders(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        SynchronizePageVariables(options);
        foreach (ReportBand band in _sourcePage.Bands.Where(band => band.Kind == ReportBandKind.ColumnHeader))
        {
            List<LayoutComponent> components = band.Components.Select(component => componentLayoutFactory.Create(component, CursorY, options)).ToList();
            ReportComponentLayoutFactory.ApplyShiftMode(band.Components, components);
            ReportComponentLayoutFactory.TranslateHorizontally(components, ContentLeft);
            ReportComponentLayoutFactory.ApplyAnchorAndDock(band.Components, components, ContentLeft, CursorY, ContentWidth, band.Height, ContentWidth, band.Height);
            ReportComponentLayoutFactory.ApplyGrowToBottom(components, CursorY, band.Height);
            AddBand(band, new LayoutBand
            {
                SourceName = band.Name,
                Kind = band.Kind,
                Bounds = new LayoutRectangle(ContentLeft, CursorY, ContentWidth, band.Height),
                Components = components,
            });
            CursorY += band.Height;
        }
    }

    /// <summary>
    /// 追加页眉。
    /// </summary>
    private void AddPageHeaders(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        SynchronizePageVariables(options);
        _headerHeightAdjustment = 0;
        foreach (ReportBand band in PageBandSelection.FixedBands(_sourcePage, ReportBandKind.PageHeader, CurrentPage.LogicalPageNumber, options))
        {
            List<LayoutComponent> components = band.Components.Select(component => componentLayoutFactory.Create(component, CursorY, options)).ToList();
            ReportComponentLayoutFactory.ApplyShiftMode(band.Components, components);
            ReportComponentLayoutFactory.TranslateHorizontally(components, ContentLeft);
            double height = band.CanShrink ? ReportLayoutEngine.ArrangeBandHeight(band, components, CursorY) : band.Height;
            // ContentTop 已包含根页眉设计高度。计入实测差值及可见子带全高，保持整组换页预估与落页一致。
            _headerHeightAdjustment += band.Kind == ReportBandKind.Child ? height : height - band.Height;
            ReportComponentLayoutFactory.ApplyAnchorAndDock(band.Components, components, ContentLeft, CursorY, ContentWidth, band.Height, ContentWidth, height);
            ReportComponentLayoutFactory.ApplyGrowToBottom(components, CursorY, height);
            AddBand(band, new LayoutBand
            {
                SourceName = band.Name,
                Kind = ReportBandKind.PageHeader,
                Bounds = new LayoutRectangle(ContentLeft, CursorY, ContentWidth, height),
                Components = components,
            });

            CursorY += height;
        }
    }

    /// <summary>
    /// 在当前物理页的可打印区起点添加 OverlayBand。叠加层始终先于其他 Band 写入，
    /// 使各渲染器按集合顺序绘制时自然成为背景，同时不会推进正文游标。
    /// </summary>
    public void AddOverlayIfNeeded(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        SynchronizePageVariables(options);
        foreach (ReportBand band in _sourcePage.Bands.Where(band => band.Kind == ReportBandKind.Overlay))
        {
            if (CurrentPage.Bands.Any(existing => existing.Kind == ReportBandKind.Overlay && existing.SourceName == band.Name))
            {
                continue;
            }

            double top = _sourcePage.Settings.TopMargin;
            List<LayoutComponent> components = band.Components.Select(component => componentLayoutFactory.Create(component, top, options)).ToList();
            ReportComponentLayoutFactory.ApplyShiftMode(band.Components, components);
            ReportComponentLayoutFactory.TranslateHorizontally(components, ContentLeft);
            ReportComponentLayoutFactory.ApplyAnchorAndDock(band.Components, components, ContentLeft, top, ContentWidth, band.Height, ContentWidth, band.Height);
            ReportComponentLayoutFactory.ApplyGrowToBottom(components, top, band.Height);
            AddBand(band, new LayoutBand
            {
                SourceName = band.Name,
                Kind = band.Kind,
                Bounds = new LayoutRectangle(ContentLeft, top, ContentWidth, band.Height),
                Components = components,
            });
        }
    }

    private ReportLayoutPage CreatePage(int pageNumber, int logicalPageNumber)
    {
        ReportLayoutPage page = new()
        {
            PageNumber = pageNumber,
            LogicalPageNumber = logicalPageNumber,
            Width = _sourcePage.Settings.Width,
            Height = _sourcePage.Settings.Height,
        };

        _document.Pages.Add(page);
        return page;
    }

    /// <summary>用本页已提交的行生成尾带并恢复上层状态，再按最终几何放置单元格子项。换页和最后一页共用此入口。</summary>
    /// <param name="componentLayoutFactory">创建固定区域组件的布局工厂。</param>
    /// <param name="options">当前布局的执行上下文和表达式入口。</param>
    private void CompleteCurrentPage(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        // 标题先于页眉且标题自身跨页时，先补齐首页固定带，再生成页脚并检查页数上限。
        AddHeadersIfNeeded(componentLayoutFactory, options);
        var context = options.ExecutionContext;
        var previous = context.FooterRows;
        context.FooterRows = _lastRowsBySource;
        try
        {
            AddColumnFooterIfNeeded(componentLayoutFactory, options);
            AddPageFooterIfNeeded(componentLayoutFactory, options);
        }
        finally
        {
            context.FooterRows = previous;
        }
        // 内联子页的表格由外层在最终几何确定后递归展开，避免同一个子项被放置两次。
        if (options.SubreportDepth > 0) return;
        // 必须在页数上限检查之前完成，否则被截断的最后一页会缺少单元格里的控件。
        for (int index = _completedBands; index < CurrentPage.Bands.Count; index++)
            TableCellComponentLayout.Expand(CurrentPage.Bands[index].Components, options.RuntimeCancellationToken);
    }

    /// <summary>在生成尾带前取本页正文下沿。末栏可能短于前栏，整页叠加层不参与占高。</summary>
    /// <returns>垂直游标与已排入各栏的实际底边中较大的毫米坐标。</returns>
    private double GetBodyBottom() => CurrentPage.Bands
        .Where(band => band.Kind != ReportBandKind.Overlay)
        .Select(band => band.Bounds.Bottom)
        .Append(CursorY)
        .Max();

    /// <summary>预留的栏尾高度只参与分页。默认紧跟本页正文，显式贴底时为后续栏尾和页脚留出空间。</summary>
    /// <param name="componentLayoutFactory">按栏尾在纸面上的实际起点布局组件的工厂。</param>
    /// <param name="options">提供本页行集和表达式上下文的布局选项。</param>
    private void AddColumnFooterIfNeeded(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        SynchronizePageVariables(options);
        if (!_sourcePage.Bands.Exists(band => band.Kind == ReportBandKind.ColumnFooter)) return;
        double remainingHeight = GetColumnFooterHeight(_sourcePage);
        double footerBottom = CurrentPage.Height - _sourcePage.Settings.BottomMargin - GetPageFooterHeight(_sourcePage, _logicalPageNumber);
        // 分页已经为栏尾预留了空间。正文末尾若有整表汇总，栏尾从汇总原点开始，汇总顺延。
        List<LayoutBand>? summaries = DetachTrailingSummaries();
        double? nextTop = summaries?[0].Bounds.Top;
        foreach (ReportBand band in _sourcePage.Bands.Where(band => band.Kind == ReportBandKind.ColumnFooter))
        {
            double top = band.PrintOnBottom ? footerBottom - remainingHeight : nextTop ?? GetBodyBottom();
            remainingHeight -= band.Height;
            nextTop = top + band.Height;
            if (CurrentPage.Bands.Any(existing => existing.Kind == ReportBandKind.ColumnFooter && existing.SourceName == band.Name))
            {
                continue;
            }

            IReadOnlyList<ReportDataRow>? previousRows = options.ExecutionContext.CurrentGroupRows;
            options.ExecutionContext.CurrentGroupRows = _pageRows.ToArray();
            try
            {
                List<LayoutComponent> components = band.Components.Select(component => componentLayoutFactory.Create(component, top, options)).ToList();
                ReportComponentLayoutFactory.ApplyShiftMode(band.Components, components);
                ReportComponentLayoutFactory.TranslateHorizontally(components, ContentLeft);
                ReportComponentLayoutFactory.ApplyAnchorAndDock(band.Components, components, ContentLeft, top, ContentWidth, band.Height, FooterWidth, band.Height);
                ReportComponentLayoutFactory.ApplyGrowToBottom(components, top, band.Height);
                AddBand(band, new LayoutBand
                {
                    SourceName = band.Name,
                    Kind = band.Kind,
                    Bounds = new LayoutRectangle(ContentLeft, top, FooterWidth, band.Height),
                    Components = components,
                });
            }
            finally
            {
                options.ExecutionContext.CurrentGroupRows = previousRows;
            }
        }

        if (summaries is null) return;
        double offset = nextTop.GetValueOrDefault() - summaries[0].Bounds.Top;
        foreach (LayoutBand summary in summaries)
        {
            ReportLayoutEngine.MoveBandToTop(summary, summary.Bounds.Top + offset);
            CurrentPage.Bands.Add(summary);
        }
    }

    /// <summary>暂存本页末尾的流式汇总带。显式贴底的汇总或栏尾已按预留区定位，保持原顺序。</summary>
    /// <returns>待移到栏尾下方的汇总带，没有需要移动的汇总时返回空引用。</returns>
    private List<LayoutBand>? DetachTrailingSummaries()
    {
        var bands = CurrentPage.Bands;
        int start = bands.FindLastIndex(band => band.Kind != ReportBandKind.ReportSummary) + 1;
        if (start == bands.Count || _sourcePage.Bands.Exists(band =>
            band.PrintOnBottom && band.Kind is ReportBandKind.ColumnFooter or ReportBandKind.ReportSummary))
            return null;

        var summaries = bands.GetRange(start, bands.Count - start);
        bands.RemoveRange(start, summaries.Count);
        return summaries;
    }

    private void AddPageFooterIfNeeded(ReportComponentLayoutFactory componentLayoutFactory, ReportLayoutOptions options)
    {
        SynchronizePageVariables(options);
        double childTop = GetBodyBottom();
        foreach (ReportBand band in PageBandSelection.FixedBands(_sourcePage, ReportBandKind.PageFooter, CurrentPage.LogicalPageNumber, options))
        {
            // 页脚本体贴底。其子带跟随本页最后一行，父带自身隐藏时子带仍可独立显示。
            double top = band.Kind == ReportBandKind.Child
                ? childTop : CurrentPage.Height - _sourcePage.Settings.BottomMargin - band.Height;
            if (band.Kind == ReportBandKind.Child) childTop += band.Height;

            if (CurrentPage.Bands.Any(existing => existing.Kind == ReportBandKind.PageFooter && existing.SourceName == band.Name))
            {
                continue;
            }

            IReadOnlyList<ReportDataRow>? previousRows = options.ExecutionContext.CurrentGroupRows;
            options.ExecutionContext.CurrentGroupRows = _pageRows.ToArray();
            try
            {
                List<LayoutComponent> components = band.Components.Select(component => componentLayoutFactory.Create(component, top, options)).ToList();
                ReportComponentLayoutFactory.ApplyShiftMode(band.Components, components);
                ReportComponentLayoutFactory.TranslateHorizontally(components, ContentLeft);
                ReportComponentLayoutFactory.ApplyAnchorAndDock(band.Components, components, ContentLeft, top, ContentWidth, band.Height, FooterWidth, band.Height);
                ReportComponentLayoutFactory.ApplyGrowToBottom(components, top, band.Height);
                AddBand(band, new LayoutBand
                {
                    SourceName = band.Name,
                    Kind = band.Kind,
                    Bounds = new LayoutRectangle(ContentLeft, top, FooterWidth, band.Height),
                    Components = components,
                });
            }
            finally
            {
                options.ExecutionContext.CurrentGroupRows = previousRows;
            }
        }
    }

    /// <summary>把当前物理页号和逻辑页号同步到统一表达式上下文。</summary>
    private void SynchronizePageVariables(ReportLayoutOptions options)
    {
        // 内联区域的局部分段没有独立纸张，系统页码始终沿用外层物理页。
        if (options.SubreportDepth > 0) return;
        options.ExecutionContext.AbsolutePageNumber = CurrentPage.PageNumber;
        options.ExecutionContext.CurrentPageNumber = CurrentPage.LogicalPageNumber;
    }

    /// <summary>无限宽页面先按正文确定最终纸宽，页脚和栏尾再按同一实际可印宽度绘制底色及锚定的组件。</summary>
    private double FooterWidth => UnlimitedWidth
        ? Math.Max(0, CurrentPage.Width - _sourcePage.Settings.LeftMargin - _sourcePage.Settings.RightMargin)
        : ContentWidth;

    private double GetContentWidth()
    {
        return _sourcePage.Settings.Width - _sourcePage.Settings.LeftMargin - _sourcePage.Settings.RightMargin;
    }

    /// <summary>为当前逻辑页实际可见的页脚预留空间，隐藏的奇偶页页脚不占用正文高度。</summary>
    private static double GetContentBottom(ReportPage page, int number) => page.Settings.UnlimitedHeight
        ? double.MaxValue / 4
        : page.Settings.Height - page.Settings.BottomMargin - GetPageFooterHeight(page, number) - GetColumnFooterHeight(page);

    private static double GetPageFooterHeight(ReportPage page, int number)
    {
        return page.Bands.Where(band => band.Visible && band.Kind == ReportBandKind.PageFooter
            && PageBandSelection.MatchesPage(band, number)).Sum(band => band.Height);
    }

    private static double GetColumnFooterHeight(ReportPage page)
    {
        return page.Bands.Where(band => band.Kind == ReportBandKind.ColumnFooter).Sum(band => band.Height);
    }
}
