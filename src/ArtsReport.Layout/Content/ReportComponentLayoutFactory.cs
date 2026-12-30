using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout.Tables.ManualBuild;

namespace ArtsReport.Layout;

/// <summary>
/// 提供报表组件布局项创建能力。
/// </summary>
internal sealed class ReportComponentLayoutFactory
{
    /// <summary>
    /// 创建组件布局项。
    /// </summary>
    /// <param name="component">报表组件。</param>
    /// <param name="bandTop">报表带顶部坐标。</param>
    /// <param name="options">布局选项。</param>
    /// <returns>组件布局项。</returns>
    public LayoutComponent Create(ReportComponent component, double bandTop, ReportLayoutOptions options)
    {
        return Create(component, bandTop, options, options.SubreportDepth);
    }

    private LayoutComponent Create(ReportComponent component, double bandTop, ReportLayoutOptions options, int subreportDepth)
    {
        try { return CreateCore(component, bandTop, options, subreportDepth); }
        catch (Exception error) when (options.ComponentFailure is not null && CanObserveFailure(error))
        {
            options.ComponentFailure(component, error);
            throw; // 只通知归属，不改变原异常类型/实例，也不从Layout反向引用脚本或设计器模块。
        }
    }

    internal static bool CanObserveFailure(Exception error) => error is not OperationCanceledException
        and not OutOfMemoryException and not StackOverflowException and not AccessViolationException;

    private LayoutComponent CreateCore(ReportComponent component, double bandTop, ReportLayoutOptions options, int subreportDepth)
    {
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        var expansion = component is TableObject sourceTable ? ManualTableExpansion.Create(sourceTable, options) : null;
        LayoutComponent layoutComponent = component switch
        {
            ZipCodeObject zipCodeObject => CreateZipCode(zipCodeObject, bandTop, options),
            TextObject textObject => CreateText(textObject, bandTop, options),
            PictureObject pictureObject => CreatePicture(pictureObject, bandTop, options),
            TableObject tableObject => CreateTable(expansion?.Output ?? tableObject, bandTop, options, expansion),
            MatrixObject matrixObject => CreateMatrix(matrixObject, bandTop, options),
            BarcodeObject barcodeObject => CreateBarcode(barcodeObject, bandTop, options),
            MapObject map => CreateMap(map, bandTop, options, subreportDepth),
            DigitalSignatureObject signature => new LayoutComponent
            {
                SourceName = signature.Name, ComponentKind = nameof(DigitalSignatureObject), Bounds = CreateBounds(signature, bandTop),
            },
            ChartObject chartObject => CreateChart(chartObject, bandTop, options),
            SubreportObject subreportObject => CreateSubreport(subreportObject, bandTop, options, subreportDepth),
            GaugeObject gauge => CreateGauge(gauge, bandTop, options, subreportDepth),
            RFIDLabel rfid => new LayoutComponent
            {
                SourceName = rfid.Name, ComponentKind = nameof(RFIDLabel), Bounds = CreateBounds(rfid, bandTop),
                Content = new RfidLayoutContent(rfid, options),
            },
            ShapeObject shapeObject => CreateShape(shapeObject, bandTop),
            LineObject lineObject => ReportPrimitiveContentFactory.CreateLineLayout(lineObject, bandTop),
            CheckBoxObject checkBoxObject => CreateCheckBox(checkBoxObject, bandTop, options),
            RichTextObject richTextObject => CreateRichText(richTextObject, bandTop, options),
            ContainerObject containerObject => CreateContainer(containerObject, bandTop, options, subreportDepth),
            _ => throw new ReportLayoutException($"暂不支持组件类型 {component.GetType().Name} 的布局。"),
        };
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        ReportStyle? namedStyle = ApplyNamedStyle(component, layoutComponent, options);
        ApplyInlineStyle(component, layoutComponent, namedStyle);
        // 数据带行外观只作用于当前准备结果。显式可见性表达式、条件格式和输出限制仍在之后生效。
        if (component is TextObject or LineObject && options.ResolveRowAppearance?.Invoke(component, options.ExecutionContext) is { } row)
        {
            if (component is TextObject && row.Foreground is not null) layoutComponent.Foreground = row.Foreground;
            if (component is LineObject && row.LineVisible is bool visible) layoutComponent.IsVisible = visible;
        }
        layoutComponent.IsVisible = ResolveOutputCondition(component.VisibleExpression, layoutComponent.IsVisible, options, nameof(component.VisibleExpression));
        ApplyConditionalFormats(component, layoutComponent, options);
        // 圆盘外圈由仪表几何描边，不再由通用容器补画四方框。
        if (component is GaugeObject { DetailedScale: true, Kind: GaugeKind.Radial })
            layoutComponent.BorderLines = ReportBorderLines.None;
        if (component is PictureObject { Source.Length: 0, ImageSourceExpression.Length: 0 } picture
            && layoutComponent.Content is PictureLayoutContent contentPicture
            && options.ResolveDisplayValue?.Invoke(picture, options.ExecutionContext) is string image)
        {
            // 静态规则只能填充空框。未命中不输出占位，不覆盖模板的可见性或打印限制。
            if (image.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                contentPicture.Source = image;
                contentPicture.SourceKind = PictureSourceKind.Base64;
            }
            else layoutComponent.IsVisible = false;
        }
        if (component is CheckBoxObject { HideIfUnchecked: true }
            && layoutComponent.Content is CheckBoxLayoutContent { IsChecked: false })
        {
            // FastReport 在数据求值后把未选中组件设为不可见；该规则必须晚于通用 Visible/条件格式应用。
            layoutComponent.IsVisible = false;
        }
        ApplyTextAutoShrink(component, layoutComponent, options);
        ApplyTextAutoWidth(component, layoutComponent, options);
        ApplyTextAutoHeight(component, layoutComponent, options);
        ReportRichTextMeasurement.Apply(component, layoutComponent, options);
        ApplyCellularTextLayout(component, layoutComponent);
        if (component is MatrixObject matrix && layoutComponent.Content is TableLayoutContent table
            && (matrix.AutoSize || table.MatrixColumnSizes.Any(size => size?.AutoSize == true) || table.Rows.Any(row => row.MatrixAppearance?.AutoSize == true)))
            MatrixAutoSizeResolver.Apply(table, layoutComponent, matrix, options);
        if (component is MatrixObject { Advanced: { } advanced } && layoutComponent.Content is TableLayoutContent grid
            && (advanced.ShowTrend || advanced.ShowProgress))
            MatrixInlineGraphics.Apply(grid, layoutComponent.Bounds.Width, advanced, options.RuntimeCancellationToken);
        if (component is TableObject autoTable)
        {
            options.MatrixPreview?.AttachSortButton(options.TableContext.Report, autoTable, (TableLayoutContent)layoutComponent.Content!);
            autoTable = expansion?.Output ?? autoTable;
            var content = (TableLayoutContent)layoutComponent.Content!;
            var designWidths = TableCellComponentLayout.NeedsArrangement(autoTable)
                ? content.ResolveColumnWidths(layoutComponent.Bounds.Width) : null;
            // 先求原始列宽，再判断整表能否容纳或是否按页宽等比收窄。两条分支必须以同一次度量为准。
            content.MeasureFittedCells = expansion?.MeasureFieldCells == true;
            TableAutoColumnWidthResolver.Apply(autoTable, layoutComponent, options);
            expansion?.FitWidth(layoutComponent);
            if (autoTable.HeaderColumnCount < 0 || !Enum.IsDefined(autoTable.PageOrder)) throw new ReportLayoutException("固定列数必须为非负整数，分页顺序必须有效。");
            if (autoTable.HorizontalPagination && autoTable.PageOrder == ReportTablePageOrder.Wrapped
                && (expansion?.HasDynamicColumns != true || !double.IsFinite(autoTable.WrappedGap) || autoTable.WrappedGap < 0))
                throw new ReportLayoutException("Wrapped 同页绕排仅支持按列构建的动态表格，且间距必须为有限非负数。");
            int columns = content.ResolveColumnWidths(layoutComponent.Bounds.Width).Count;
            content.HeaderColumnCount = autoTable.RepeatHeader || autoTable.RepeatRowHeaders ? Math.Min(autoTable.HeaderColumnCount, Math.Max(0, columns - 1)) : 0;
            if (autoTable.HorizontalPagination)
                content.ColumnPagination = TableColumnPaginationResolver.Resolve(autoTable.Columns, columns, content.HeaderColumnCount, options.RuntimeCancellationToken);
            TableAutoRowHeightResolver.Apply(autoTable, layoutComponent, options);
            if (designWidths is not null)
                TableCellComponentLayout.Arrange(autoTable, layoutComponent, designWidths, options.RuntimeCancellationToken);
        }
        layoutComponent.CanBreak = component.CanBreak;
        layoutComponent.GrowToBottom = component.GrowToBottom;
        layoutComponent.Printable = ResolveOutputCondition(component.PrintableExpression, component.Printable, options, nameof(component.PrintableExpression));
        layoutComponent.Exportable = ResolveOutputCondition(component.ExportableExpression, component.Exportable, options, nameof(component.ExportableExpression));
        if (component.Hyperlink is { Kind: not ReportHyperlinkKind.None } hyperlink)
        {
            layoutComponent.HyperlinkKind = hyperlink.Kind;
            layoutComponent.HyperlinkValue = ResolveText(hyperlink.Value, hyperlink.Expression, options);
            layoutComponent.HyperlinkOpenInNewTab = hyperlink.OpenLinkInNewTab;
            if (hyperlink.Kind is ReportHyperlinkKind.DetailReport or ReportHyperlinkKind.DetailPage)
            {
                // 明细值已在当前数据行求值，后续点击只使用准备结果，不能重新读取最后一行。
                layoutComponent.DetailTarget = hyperlink.DetailTarget;
                layoutComponent.DetailParameterName = hyperlink.DetailParameterName;
            }
        }
        if (!string.IsNullOrWhiteSpace(component.Bookmark))
        {
            layoutComponent.Bookmark = ResolveText(component.Bookmark, null, options);
        }
        if (!string.IsNullOrWhiteSpace(component.OutlineExpression))
        {
            layoutComponent.OutlineText = ResolveText(string.Empty, component.OutlineExpression, options);
        }
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        return layoutComponent;
    }

    /// <summary>将当前行的可见、打印或导出表达式冻结为布尔值，避免导出时再访问已切换的数据行。</summary>
    /// <param name="expression">可选条件。非空时优先于组件的静态开关。</param>
    /// <param name="fallback">没有表达式时使用的静态值。</param>
    /// <param name="options">含当前表、行、参数和取消令牌的布局选项。</param>
    /// <param name="property">用于定位无效条件的属性名。</param>
    /// <returns>本次准备的开关值。</returns>
    /// <exception cref="ReportLayoutException">无法求值或得到非布尔值时拒绝输出，避免意外放开受限内容。</exception>
    private static bool ResolveOutputCondition(string? expression, bool fallback, ReportLayoutOptions options, string property)
    {
        if (string.IsNullOrWhiteSpace(expression)) return fallback;
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        if (options.EvaluateExpression is null) throw new ReportLayoutException($"组件 {property} 需要表达式求值器。");
        object? result = options.EvaluateExpression(expression, options.ExecutionContext);
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        return result is bool value ? value : throw new ReportLayoutException($"组件 {property} 必须返回布尔值。");
    }

    /// <summary>
    /// 在 Band 的运行时高度确定后，把启用 GrowToBottom 的组件底边延伸到 Band 底部。
    /// </summary>
    /// <param name="components">已经完成表达式和动态高度计算的布局组件。</param>
    /// <param name="bandTop">Band 在页面中的顶部位置。</param>
    /// <param name="bandHeight">Band 的最终运行时高度。</param>
    internal static void ApplyGrowToBottom(IEnumerable<LayoutComponent> components, double bandTop, double bandHeight)
    {
        double bandBottom = bandTop + Math.Max(0, bandHeight);
        foreach (LayoutComponent component in components.Where(item => item.GrowToBottom))
        {
            // 组件可能因非法旧模板位于 Band 底部之外，此时保持最小非负高度，不能反向拉伸。
            component.Bounds = component.Bounds with { Height = Math.Max(0, bandBottom - component.Bounds.Top) };
        }
    }

    /// <summary>
    /// 按 FastReport ShiftMode 规则传播上方组件增长或收缩产生的纵向位移。
    /// </summary>
    /// <param name="sources">设计期组件集合，顺序必须与布局组件一致。</param>
    /// <param name="components">已完成 CanGrow/CanShrink 高度计算的布局组件集合。</param>
    internal static void ApplyShiftMode(IReadOnlyList<ReportComponent> sources, IList<LayoutComponent> components)
    {
        if (sources.Count != components.Count || sources.Count < 2) return;

        // FastReport 先按设计期 Top 排序，再让每个高度变化向后传播；同一 Top 保持模板层级顺序。
        List<int> order = Enumerable.Range(0, sources.Count)
            .OrderBy(index => sources[index].Top)
            .ThenBy(index => index)
            .ToList();
        double[] shifts = new double[sources.Count];
        const double epsilon = .0001;

        for (int orderIndex = 0; orderIndex < order.Count; orderIndex++)
        {
            int parentIndex = order[orderIndex];
            ReportComponent parent = sources[parentIndex];
            // FastReport 只为显式 CanGrow/CanShrink 对象计算可传播高度差；表格实际行高等结构修正不属于 ShiftMode。
            if (!parent.CanGrow && !parent.CanShrink) continue;
            double heightDelta = components[parentIndex].Bounds.Height - parent.Height;
            if (Math.Abs(heightDelta) < epsilon) continue;

            for (int childOrderIndex = orderIndex + 1; childOrderIndex < order.Count; childOrderIndex++)
            {
                int childIndex = order[childOrderIndex];
                ReportComponent child = sources[childIndex];
                if (child.ShiftMode == ReportComponentShiftMode.Never || child.Top < parent.Top + parent.Height - epsilon) continue;
                bool horizontallySeparated = child.Left > parent.Left + parent.Width - epsilon
                    || parent.Left > child.Left + child.Width - epsilon;
                if (child.ShiftMode == ReportComponentShiftMode.WhenOverlapped && horizontallySeparated) continue;

                double propagatedShift = heightDelta + shifts[parentIndex];
                shifts[childIndex] = heightDelta > 0
                    ? Math.Max(propagatedShift, shifts[childIndex])
                    : Math.Min(propagatedShift, shifts[childIndex]);
            }
        }

        for (int index = 0; index < components.Count; index++)
        {
            if (Math.Abs(shifts[index]) < epsilon) continue;
            components[index].Bounds = components[index].Bounds with { Top = components[index].Bounds.Top + shifts[index] };
        }
    }

    /// <summary>平移带中顶层布局组件；容器子对象仍为局部坐标，不能递归再加一次页面偏移。</summary>
    internal static void TranslateHorizontally(IEnumerable<LayoutComponent> components, double offset)
    {
        foreach (LayoutComponent component in components)
            component.Bounds = component.Bounds with { Left = component.Bounds.Left + offset };
    }

    /// <summary>
    /// 按 FastReport 创建顺序应用 Anchor 与 Dock，并让停靠对象逐项消耗容器剩余区域。
    /// </summary>
    /// <param name="sources">设计期组件集合，顺序必须与布局组件一致。</param>
    /// <param name="components">已完成内容测量与 ShiftMode 的布局组件集合。</param>
    /// <param name="containerLeft">布局坐标系中的容器左边缘。</param>
    /// <param name="containerTop">布局坐标系中的容器上边缘。</param>
    /// <param name="designWidth">设计期容器宽度。</param>
    /// <param name="designHeight">设计期容器高度。</param>
    /// <param name="runtimeWidth">运行时容器宽度。</param>
    /// <param name="runtimeHeight">运行时容器高度。</param>
    internal static void ApplyAnchorAndDock(
        IReadOnlyList<ReportComponent> sources,
        IList<LayoutComponent> components,
        double containerLeft,
        double containerTop,
        double designWidth,
        double designHeight,
        double runtimeWidth,
        double runtimeHeight)
    {
        if (sources.Count != components.Count) return;
        double deltaWidth = runtimeWidth - designWidth;
        double deltaHeight = runtimeHeight - designHeight;
        LayoutRectangle remaining = new(containerLeft, containerTop, runtimeWidth, runtimeHeight);

        for (int index = 0; index < components.Count; index++)
        {
            ReportComponent source = sources[index];
            LayoutRectangle bounds = components[index].Bounds;
            bool anchorLeft = source.Anchor.HasFlag(ReportAnchorStyles.Left);
            bool anchorTop = source.Anchor.HasFlag(ReportAnchorStyles.Top);
            bool anchorRight = source.Anchor.HasFlag(ReportAnchorStyles.Right);
            bool anchorBottom = source.Anchor.HasFlag(ReportAnchorStyles.Bottom);

            if (anchorRight)
            {
                bounds = anchorLeft ? bounds with { Width = bounds.Width + deltaWidth } : bounds with { Left = bounds.Left + deltaWidth };
            }
            else if (!anchorLeft)
            {
                bounds = bounds with { Left = bounds.Left + (deltaWidth / 2) };
            }
            if (anchorBottom)
            {
                bounds = anchorTop ? bounds with { Height = bounds.Height + deltaHeight } : bounds with { Top = bounds.Top + deltaHeight };
            }
            else if (!anchorTop)
            {
                bounds = bounds with { Top = bounds.Top + (deltaHeight / 2) };
            }

            bounds = source.Dock switch
            {
                ReportDockStyle.Left => new LayoutRectangle(remaining.Left, remaining.Top, bounds.Width, remaining.Height),
                ReportDockStyle.Top => new LayoutRectangle(remaining.Left, remaining.Top, remaining.Width, bounds.Height),
                ReportDockStyle.Right => new LayoutRectangle(remaining.Right - bounds.Width, remaining.Top, bounds.Width, remaining.Height),
                ReportDockStyle.Bottom => new LayoutRectangle(remaining.Left, remaining.Bottom - bounds.Height, remaining.Width, bounds.Height),
                ReportDockStyle.Fill => remaining,
                _ => bounds,
            };
            components[index].Bounds = bounds;

            remaining = source.Dock switch
            {
                ReportDockStyle.Left => new LayoutRectangle(remaining.Left + bounds.Width, remaining.Top, remaining.Width - bounds.Width, remaining.Height),
                ReportDockStyle.Top => new LayoutRectangle(remaining.Left, remaining.Top + bounds.Height, remaining.Width, remaining.Height - bounds.Height),
                ReportDockStyle.Right => new LayoutRectangle(remaining.Left, remaining.Top, remaining.Width - bounds.Width, remaining.Height),
                ReportDockStyle.Bottom => new LayoutRectangle(remaining.Left, remaining.Top, remaining.Width, remaining.Height - bounds.Height),
                ReportDockStyle.Fill => new LayoutRectangle(remaining.Left, remaining.Top, 0, 0),
                _ => remaining,
            };
        }
    }

    /// <summary>按最终字体、文本和换行设置计算 TextObject 的 CanGrow/CanShrink 运行时高度。</summary>
    private static void ApplyTextAutoHeight(ReportComponent source, LayoutComponent target, ReportLayoutOptions options)
    {
        if (source is not TextObject text || target.Content is not TextLayoutContent content) return;
        double allowance = LegacyTextMetrics.PrepareLines(target, content, options);
        if (!source.CanGrow && !source.CanShrink) return;
        if (options.PreserveEmptyTextHeight && string.IsNullOrEmpty(content.Text)) return;
        double fontSize = Math.Max(1, target.FontSize ?? 10);
        double lineHeightFactor = text.LineHeight > 0 ? text.LineHeight : 1.2;
        double lineHeight = content.FixedLineHeight > 0 ? content.FixedLineHeight : fontSize * 0.3527777778 * lineHeightFactor;
        var padding = content.Padding;
        double width = padding is null ? target.Bounds.Width : ReportPaddingGeometry.ContentBounds(target.Bounds, padding, 1).Width;
        int lineCount = content.MeasuredLines?.Count ?? (options.TextMeasurer is null
            ? TextLayoutLineBreaker.BreakLines(content.Text, width, fontSize, text.WordWrap).Count
            : string.IsNullOrEmpty(content.Text) ? 0 : MeasuredTextLineBreaker.BreakLines(content.Text, width,
                candidate => ReportTextMeasurement.MeasureWidth(candidate, target, options), text.WordWrap).Count);
        double requiredHeight = lineCount == 0 ? 0 : lineCount * lineHeight + allowance + (padding?.Top ?? 0) + (padding?.Bottom ?? 0);
        double height = target.Bounds.Height;
        if (source.CanGrow && requiredHeight > height) height = requiredHeight;
        if (source.CanShrink && requiredHeight < height) height = requiredHeight;
        target.Bounds = new LayoutRectangle(target.Bounds.Left, target.Bounds.Top, target.Bounds.Width, height);
    }

    /// <summary>按最终文本和最终字号计算运行时宽度，所有导出器共用同一几何结果。</summary>
    private static void ApplyTextAutoWidth(ReportComponent source, LayoutComponent target, ReportLayoutOptions options)
    {
        if (source is not TextObject { AutoWidth: true } || target.Content is not TextLayoutContent content || string.IsNullOrEmpty(content.Text)) return;
        double measuredWidth = MeasuredTextLineBreaker.SplitLines(content.Text)
            .Max(line => ReportTextMeasurement.MeasureWidth(line, target, options));
        // 预留半毫米抗锯齿余量，避免不同平台字体栅格化时裁掉最右侧笔画。
        double width = content.UseLegacyFontMetrics ? LegacyTextMetrics.MeasureAutoWidth(measuredWidth, target) : measuredWidth + .5;
        target.Bounds = target.Bounds with { Width = width + (content.Padding?.Left ?? 0) + (content.Padding?.Right ?? 0) };
    }

    /// <summary>仅对启用字号缩小的文本试排，按最终样式和内框选取能放下全文的字号。</summary>
    /// <param name="source">提供缩小开关和最低字号的源组件，不回写模板。</param>
    /// <param name="target">已解析样式和显示值的组件，仅调整本次布局的字号。</param>
    /// <param name="options">本次准备使用的字体测量和取消策略。</param>
    private static void ApplyTextAutoShrink(ReportComponent source, LayoutComponent target, ReportLayoutOptions options)
    {
        if (source is not TextObject { AutoShrink: TextAutoShrinkMode.FontSize } text || target.Content is not TextLayoutContent content || string.IsNullOrEmpty(content.Text)) return;
        double high = target.FontSize ?? 10;
        double low = Math.Max(1, text.AutoShrinkMinSize);
        // 最小字号高于原字号时不放大。整行已适配时保留原值，包括继承来的空字号。
        if (low >= high) return;
        var area = content.Padding is { } padding ? ReportPaddingGeometry.ContentBounds(target.Bounds, padding, 1) : target.Bounds;
        if (FitsTextArea(target, content, area, options)) return;
        target.FontSize = low;
        if (!FitsTextArea(target, content, area, options)) return;
        // 最多试排 14 次，保留实际测过且能放下的下界。到达下限仍溢出时由既有裁切策略处理。
        for (int i = 0; i < 14 && high - low > .01; i++)
        {
            double size = (low + high) / 2;
            target.FontSize = size;
            if (FitsTextArea(target, content, area, options)) low = size;
            else high = size;
        }
        target.FontSize = low;
    }

    /// <summary>按显式换行和自动折行检查文字块。禁止折行时也要逐行测量，不能将多行字符数相加。</summary>
    /// <param name="style">包含候选字号的布局组件。</param>
    /// <param name="content">尚未应用裁剪或省略号的文字及行距设置。</param>
    /// <param name="area">扣除四边留白后的可用区域，单位为毫米。</param>
    /// <param name="options">与最终排版一致的测量策略。</param>
    /// <returns>每行宽度和文字块总高度均不超限时返回真。</returns>
    private static bool FitsTextArea(LayoutComponent style, TextLayoutContent content, LayoutRectangle area, ReportLayoutOptions options)
    {
        if (area.Width <= 0 || area.Height <= 0) return false;
        double size = style.FontSize ?? 10;
        double height = content.FixedLineHeight;
        double allowance = 0;
        IReadOnlyList<string> lines;
        if (content.UseLegacyFontMetrics)
        {
            // 旧宿主会把实测行高和视觉行写入准备结果，试排使用副本，避免冻结第一次测量的字号。
            TextLayoutContent trial = new()
            {
                Text = content.Text, WordWrap = content.WordWrap, Padding = content.Padding,
                LineHeight = content.LineHeight, FixedLineHeight = height, UseLegacyFontMetrics = true,
            };
            allowance = LegacyTextMetrics.PrepareLines(style, trial, options);
            lines = trial.MeasuredLines!;
            height = trial.FixedLineHeight;
        }
        else
        {
            lines = options.TextMeasurer is null
                ? TextLayoutLineBreaker.BreakLines(content.Text, area.Width, size, content.WordWrap)
                : MeasuredTextLineBreaker.BreakLines(content.Text, area.Width,
                    line => ReportTextMeasurement.MeasureWidth(line, style, options), content.WordWrap);
        }
        if (height <= 0) height = LayoutUnitConverter.PixelsToMillimeters(ReportUnitConverter.PointsToPixels(size))
            * (content.LineHeight > 0 ? content.LineHeight : 1.2);
        return lines.Count * height + allowance <= area.Height + .000001
            && lines.All(line => ReportTextMeasurement.MeasureWidth(line, style, options) <= area.Width + .000001);
    }
    private static ReportStyle? ApplyNamedStyle(ReportComponent source, LayoutComponent target, ReportLayoutOptions options)
    {
        if (string.IsNullOrWhiteSpace(source.StyleName)) return null;
        ReportStyle? style = options.Styles.FirstOrDefault(item => string.Equals(item.Name, source.StyleName, StringComparison.OrdinalIgnoreCase));
        if (style is null) return null;
        if (style.ApplyFont)
        {
            target.FontFamily = style.FontFamily;
            target.FontSize = style.FontSize;
            target.Bold = style.Bold;
            target.Italic = style.Italic;
            if (source is TextObject text && target.Content is TextLayoutContent content)
                content.Underline = text.ResolveUnderline(style);
        }
        if (style.ApplyTextFill) target.Foreground = style.Foreground;
        if (style.ApplyFill) target.Background = style.Background;
        if (style.ApplyBorder)
        {
            target.BorderLines = style.BorderLines;
            target.BorderColor = style.BorderColor;
            target.BorderWidth = style.BorderWidth;
        }
        return style;
    }
    private static void ApplyInlineStyle(ReportComponent source, LayoutComponent target, ReportStyle? namedStyle)
    {
        target.IsVisible = source.IsVisible;
        target.FontFamily = source.FontFamily ?? target.FontFamily;
        target.FontSize = source.FontSize ?? target.FontSize;
        target.Foreground = source.Foreground ?? target.Foreground;
        target.Background = source.Background ?? target.Background;
        target.GlassBlend = Math.Clamp(source.GlassBlend, 0, 1);
        target.TextureFill = source.TextureFill;
        target.TextTextureFill = source.TextTextureFill;
        target.Editable = source is TextObject { Editable: true } or CheckBoxObject { Editable: true };
        target.Bold = source.Bold ?? target.Bold;
        target.Italic = source.Italic ?? target.Italic;
        // ReportComponent 的无边框是历史默认值，并不能区分“未设置”和“显式清除”。
        // 有命名样式边框时把 None 视为继承；组件出现任意边线后，颜色与宽度作为一组内联覆盖。
        if (namedStyle?.ApplyBorder != true || source.BorderLines != ReportBorderLines.None)
        {
            target.BorderLines = source.BorderLines;
            target.BorderColor = source.BorderColor;
            target.BorderWidth = source.BorderWidth;
        }
    }
    private static void ApplyConditionalFormats(ReportComponent source, LayoutComponent target, ReportLayoutOptions options)
    {
        int ordinal = -1;
        foreach (ReportConditionalFormat format in source.ConditionalFormats)
        {
            ordinal++;
            if (format.GetValidationError() is string error) throw new ReportLayoutException(error);
            if (string.IsNullOrWhiteSpace(format.Condition)) continue;
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            if (options.EvaluateExpression is null) throw new ReportLayoutException("组件条件样式需要表达式求值器。");
            bool matches;
            try
            {
                object? result = options.EvaluateExpression(format.Condition, options.ExecutionContext);
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (result is not bool value) throw new ReportLayoutException("组件条件样式必须返回布尔值。");
                matches = value;
            }
            catch (Exception failure) when (options.ComponentConditionFailure is not null && CanObserveFailure(failure))
            {
                // 单次求值与原bool校验同属该规则；原异常/取消仍传播，不把其他布局校验纳入。
                options.ComponentConditionFailure(source, ordinal, failure);
                throw;
            }
            if (!matches) continue;
            target.Foreground = format.Foreground ?? target.Foreground;
            target.Background = format.Background ?? target.Background;
            target.FontSize = format.FontSize ?? target.FontSize;
            target.FontFamily = format.FontFamily ?? target.FontFamily;
            target.BorderLines = format.BorderLines ?? target.BorderLines;
            target.BorderColor = format.BorderColor ?? target.BorderColor;
            target.BorderWidth = format.BorderWidth ?? target.BorderWidth;
            target.Bold = format.Bold ?? target.Bold;
            target.Italic = format.Italic ?? target.Italic;
            target.IsVisible = format.Visible ?? target.IsVisible;
        }
    }

    private static LayoutComponent CreateText(TextObject textObject, double bandTop, ReportLayoutOptions options)
    {
        // 只处理完整的副本名占位符，不从业务数据、静态文本或模板脚本的输出中查找替换标记。
        string? expression = string.IsNullOrWhiteSpace(textObject.Expression) ? textObject.Text : textObject.Expression;
        bool copyLabel = textObject.GetType() == typeof(TextObject) && textObject.AllowExpressions &&
            (string.Equals(expression, "[CopyName#]", StringComparison.OrdinalIgnoreCase)
                || string.Equals(textObject.Expression, "CopyName#", StringComparison.OrdinalIgnoreCase));
        ResolvedTextValue resolved = new(null, null, null, true);
        string text = copyLabel ? options.CopyNames?[0] ?? string.Empty : ResolveText(textObject, options, out resolved);
        string? markup = textObject.HtmlTags && textObject.GetType() == typeof(TextObject) && !copyLabel ? text : null;
        if (markup is not null)
            text = RichTextPlainTextConverter.ToPlainText(new RichTextLayoutContent { Content = markup, IsHtml = true });
        bool legacy = options.UseLegacyTextLayout && textObject is not CellularTextObject;
        // 两端对齐依赖明确的软换行。设计器还需为自动增高段落的回退字体留足行高，普通 SDK 保留原换行策略。
        bool measureParagraph = textObject is not CellularTextObject && textObject.WordWrap
            && (textObject.HorizontalAlignment == TextHorizontalAlignment.Justify || (options.PremeasureParagraphs && textObject.CanGrow));
        // 末尾分隔符结束当前段落。仅移去一个行结束符，保留内部空行、显式附加的空行和模板原文。
        if (legacy && text.Length != 0 && text[^1] is '\r' or '\n')
            text = text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2] : text[..^1];

        LayoutRectangle bounds = CreateBounds(textObject, bandTop);
        if (textObject.RowStepX != 0)
        {
            // 从原始位置和绝对行号求值，试排、分页和双遍重算不能重复累加。
            int index = Math.Max(0, options.ExecutionContext.RowNumbers.Absolute - 1);
            double left = bounds.Left + index * textObject.RowStepX;
            if (!double.IsFinite(left))
                throw new ReportLayoutException($"文本 {textObject.Name} 的横向步长导致坐标溢出。");
            bounds = bounds with { Left = left };
        }
        return new LayoutComponent
        {
            SourceName = textObject.Name,
            ComponentKind = nameof(TextObject),
            // 旧版普通文本未写 Font 时以 Arial 为主字体。后续命名样式、内联字体和条件格式仍优先。
            FontFamily = legacy && textObject.GetType() == typeof(TextObject) ? "Arial" : null,
            FormatString = !string.IsNullOrWhiteSpace(textObject.FormatString) ? textObject.FormatString : resolved.ExcelFormat,
            Bounds = bounds,
            Content = new TextLayoutContent
            {
                Text = text,
                FormattedHtml = markup,
                CopyNames = copyLabel ? options.CopyNames : null,
                NumericValue = resolved.Numeric,
                DateTimeValue = resolved.Date,
                TimeSpanValue = resolved.Time,
                PreserveText = resolved.PreserveText,
                WordWrap = textObject.WordWrap,
                UseLegacyFontMetrics = (legacy || measureParagraph) && textObject.Angle == 0
                    && options.TextMeasurer is IReportFontMetricsProvider,
                Underline = textObject.ResolveUnderline(null),
                Padding = ReportPaddingGeometry.Copy(textObject.Padding),
                ClipToObjectBounds = legacy && textObject.Angle == 0,
                RightToLeft = options.ResolveRightToLeft?.Invoke(textObject, options.ExecutionContext) == true,
                HorizontalAlignment = textObject.HorizontalAlignment,
                VerticalAlignment = textObject.VerticalAlignment,
                Angle = textObject.Angle,
                Trimming = textObject.Trimming,
                LineHeight = textObject.LineHeight,
                FixedLineHeight = textObject.FixedLineHeight,
                IsCellular = textObject is CellularTextObject,
            },
        };
    }

    /// <summary>创建 FastReport ZipCodeObject 的确定性矢量布局，不让各输出端重复解释数字。</summary>
    private static LayoutComponent CreateZipCode(ZipCodeObject source, double bandTop, ReportLayoutOptions options)
    {
        string resolved = ResolveText(source, options);
        string digits = new(resolved.Where(char.IsDigit).Take(Math.Clamp(source.SegmentCount, 1, 64)).ToArray());
        int segmentCount = Math.Clamp(source.SegmentCount, 1, 64);
        double segmentWidth = Math.Max(.5, source.SegmentWidth);
        double segmentHeight = Math.Max(1, source.SegmentHeight);
        double spacing = Math.Max(segmentWidth, source.Spacing);
        ZipCodeLayoutContent content = new() { Text = digits };
        for (int index = 0; index < segmentCount; index++)
        {
            double left = index * spacing;
            LayoutRectangle segment = new(left, 0, segmentWidth, segmentHeight);
            content.Segments.Add(segment);
            if (source.ShowGrid) AddZipCodeRectangle(content.Strokes, segment, ZipCodeStrokeKind.Grid, .18);
            if (source.ShowMarkers)
            {
                content.Strokes.Add(new ZipCodeLayoutStroke { Kind = ZipCodeStrokeKind.Marker, X1 = left, Y1 = 0, X2 = left + segmentWidth, Y2 = 0, Width = .7 });
            }
            if (index < digits.Length) AddZipCodeDigit(content.Strokes, digits[index], segment, source.ShowMarkers);
        }
        return new LayoutComponent
        {
            SourceName = source.Name,
            ComponentKind = nameof(ZipCodeObject),
            Bounds = CreateBounds(source, bandTop),
            Content = content,
        };
    }

    /// <summary>把一个数字转换为共享七段矢量笔画；非数字字符不会生成错误图形。</summary>
    private static void AddZipCodeDigit(ICollection<ZipCodeLayoutStroke> strokes, char digit, LayoutRectangle bounds, bool reserveMarker)
    {
        const string patterns = "abcdef|bc|abdeg|abcdg|bcfg|acdfg|acdefg|abc|abcdefg|abcdfg";
        if (digit is < '0' or > '9') return;
        string pattern = patterns.Split('|')[digit - '0'];
        double left = bounds.Left + bounds.Width * .18;
        double right = bounds.Right - bounds.Width * .18;
        double top = bounds.Top + bounds.Height * (reserveMarker ? .17 : .08);
        double middle = bounds.Top + bounds.Height * .52;
        double bottom = bounds.Bottom - bounds.Height * .08;
        double width = Math.Max(.25, Math.Min(bounds.Width, bounds.Height) * .09);
        Dictionary<char, (double X1, double Y1, double X2, double Y2)> definitions = new()
        {
            ['a'] = (left, top, right, top), ['b'] = (right, top, right, middle), ['c'] = (right, middle, right, bottom),
            ['d'] = (left, bottom, right, bottom), ['e'] = (left, middle, left, bottom), ['f'] = (left, top, left, middle),
            ['g'] = (left, middle, right, middle),
        };
        foreach (char part in pattern)
        {
            (double x1, double y1, double x2, double y2) = definitions[part];
            strokes.Add(new ZipCodeLayoutStroke { Kind = ZipCodeStrokeKind.Digit, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Width = width });
        }
    }

    /// <summary>把邮编段矩形展开为四条共享矢量线段。</summary>
    private static void AddZipCodeRectangle(ICollection<ZipCodeLayoutStroke> strokes, LayoutRectangle bounds, ZipCodeStrokeKind kind, double width)
    {
        strokes.Add(new ZipCodeLayoutStroke { Kind = kind, X1 = bounds.Left, Y1 = bounds.Top, X2 = bounds.Right, Y2 = bounds.Top, Width = width });
        strokes.Add(new ZipCodeLayoutStroke { Kind = kind, X1 = bounds.Right, Y1 = bounds.Top, X2 = bounds.Right, Y2 = bounds.Bottom, Width = width });
        strokes.Add(new ZipCodeLayoutStroke { Kind = kind, X1 = bounds.Right, Y1 = bounds.Bottom, X2 = bounds.Left, Y2 = bounds.Bottom, Width = width });
        strokes.Add(new ZipCodeLayoutStroke { Kind = kind, X1 = bounds.Left, Y1 = bounds.Bottom, X2 = bounds.Left, Y2 = bounds.Top, Width = width });
    }

    /// <summary>为 CellularTextObject 生成跨输出端共享的完整格阵及字符位置。</summary>
    private static void ApplyCellularTextLayout(ReportComponent source, LayoutComponent target)
    {
        if (source is not CellularTextObject cellular || target.Content is not TextLayoutContent content) return;
        target.ComponentKind = nameof(CellularTextObject);
        content.CellBorderStyle = cellular.CellBorderStyle;
        CellularTextGrid grid = new(cellular, target.Bounds.Width, target.Bounds.Height, target.FontSize ?? 10);
        var cells = grid.Arrange(content.Text, content.WordWrap, content.HorizontalAlignment);
        for (int row = 0; row < grid.Rows; row++)
        {
            for (int column = 0; column < grid.Columns; column++)
            {
                content.Cells.Add(new CellularTextLayoutCell
                {
                    Bounds = new LayoutRectangle(column * (grid.Width + grid.GapX), row * (grid.Height + grid.GapY), grid.Width, grid.Height),
                    Text = cells[row * grid.Columns + column],
                });
            }
        }
    }

    /// <summary>地图仅使用已解析的报表数据表，绝不根据模板路径或图层名称自行打开外部资源。</summary>
    private LayoutComponent CreateMap(MapObject map, double bandTop, ReportLayoutOptions options, int depth)
    {
        ReportDataTable? table = null;
        if (!string.IsNullOrWhiteSpace(map.DataSourceName) && !options.ExecutionContext.TryGetTable(map.DataSourceName, out table))
            throw new ReportLayoutException($"地图 {map.Name} 的数据源 {map.DataSourceName} 不存在。");
        var link = map.Hyperlink;
        Dictionary<string, (string Key, string Label)>? bindings = link is
            { Kind: ReportHyperlinkKind.DetailPage or ReportHyperlinkKind.DetailReport, DetailTarget.Length: > 0 }
            ? new(StringComparer.Ordinal) : null;
        var geometry = Maps.MapGeometry.CreateLayer(map, table, options.RuntimeCancellationToken, bindings);
        var layout = CreateContainer(geometry, bandTop, options, depth);
        var container = (ContainerLayoutContent)layout.Content!;
        container.IsMap = true;
        if (bindings is null || link is null) return layout;
        foreach (var item in container.Components)
        {
            if (!bindings.TryGetValue(item.SourceName, out var region)) continue;
            item.HyperlinkKind = link.Kind;
            item.DetailTarget = link.DetailTarget;
            item.DetailParameterName = link.DetailParameterName;
            item.HyperlinkValue = region.Key;
            item.MapRegionLabel = region.Label;
        }
        return layout;
    }

    /// <summary>只在准备当前行时求值，失败时明确指出仪表名称。复用普通容器的分层输出与快照。</summary>
    private LayoutComponent CreateGauge(GaugeObject source, double bandTop, ReportLayoutOptions options, int depth)
    {
        double value = source.Value;
        if (!string.IsNullOrWhiteSpace(source.Expression))
        {
            var raw = options.EvaluateExpression?.Invoke(source.Expression, options.ExecutionContext);
            if (raw is null or bool || !double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw new ReportLayoutException($"仪表 {source.Name} 的表达式需要返回数值。");
        }
        return CreateContainer(GaugeGeometry.Create(source, value), bandTop, options, depth);
    }

    /// <summary>递归布局容器子对象，并在容器允许伸缩时按子对象实际底边修正高度。</summary>
    private LayoutComponent CreateContainer(ContainerObject source, double bandTop, ReportLayoutOptions options, int subreportDepth)
    {
        if (source.Components.OfType<TableObject>().Any(table => table.Rows.Any(row => row.PageBreak || row.KeepRows > 1)
            || (table.HorizontalPagination && table.Columns.Any(column => column.PageBreak || column.KeepColumns > 1))))
            throw new ReportLayoutException("容器内Table的行列分页尚未接入页面管线，请把带分页指令的表格放在独立报表带。");
        List<LayoutComponent> children = source.Components.Select(component => Create(component, 0, options, subreportDepth)).ToList();
        ApplyShiftMode(source.Components, children);
        double contentHeight = children.Count == 0 ? 0 : children.Max(component => component.Bounds.Bottom);
        double runtimeHeight = source.Height;
        if (source.CanGrow && contentHeight > runtimeHeight) runtimeHeight = contentHeight;
        if (source.CanShrink && contentHeight < runtimeHeight) runtimeHeight = contentHeight;
        ApplyAnchorAndDock(source.Components, children, 0, 0, source.Width, source.Height, source.Width, runtimeHeight);
        ApplyGrowToBottom(children, 0, runtimeHeight);
        return new LayoutComponent
        {
            SourceName = source.Name,
            ComponentKind = nameof(ContainerObject),
            Bounds = new LayoutRectangle(source.Left, bandTop + source.Top, source.Width, runtimeHeight),
            Content = new ContainerLayoutContent { Components = children },
        };
    }

    private static LayoutComponent CreatePicture(PictureObject pictureObject, double bandTop, ReportLayoutOptions options)
    {
        return new LayoutComponent
        {
            SourceName = pictureObject.Name,
            ComponentKind = nameof(PictureObject),
            Bounds = CreateBounds(pictureObject, bandTop),
            Content = ReportPrimitiveContentFactory.CreatePicture(pictureObject, ResolvePictureSource(pictureObject, options)),
        };
    }

    /// <summary>按 ImageSourceExpression、DataField、固定来源的优先级解析运行时图片内容。</summary>
    private static string ResolvePictureSource(PictureObject picture, ReportLayoutOptions options)
    {
        object? value = null;
        if (!string.IsNullOrWhiteSpace(picture.ImageSourceExpression))
        {
            value = options.EvaluateExpression is null
                ? picture.ImageSourceExpression
                : options.EvaluateExpression(picture.ImageSourceExpression, options.ExecutionContext);
        }
        else if (picture.SourceKind == PictureSourceKind.DataField && !string.IsNullOrWhiteSpace(picture.Source))
        {
            value = options.EvaluateExpression is null
                ? picture.Source
                : options.EvaluateExpression(picture.Source, options.ExecutionContext);
        }
        else
        {
            value = picture.Source;
        }

        return value switch
        {
            null => string.Empty,
            byte[] bytes => $"data:{DetectPictureMimeType(bytes)};base64,{Convert.ToBase64String(bytes)}",
            ReadOnlyMemory<byte> memory => $"data:{DetectPictureMimeType(memory.Span)};base64,{Convert.ToBase64String(memory.Span)}",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }

    /// <summary>根据常用文件头推断字节图片类型；未知格式使用通用二进制类型。</summary>
    private static string DetectPictureMimeType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        if (bytes.StartsWith("GIF8"u8)) return "image/gif";
        if (bytes.StartsWith("BM"u8)) return "image/bmp";
        return "application/octet-stream";
    }

    private LayoutComponent CreateTable(TableObject tableObject, double bandTop, ReportLayoutOptions options, ManualTableExpansion? expansion)
    {
        if (tableObject.HeaderRowCount < 0) throw new ReportLayoutException("固定表头行数必须为非负整数。");
        int headerCount = tableObject.GetEffectiveHeaderRowCount();
        // 重复区域与明细区域之间的纵向合并不能在续页被复制半个；表头内部的合并仍完整重复。
        if (tableObject.RepeatHeader && tableObject.HeaderRowCount is not null)
            for (int row = 0; row < headerCount; row++)
                if (tableObject.Rows[row].Cells.Any(cell => Math.Max(1, cell.RowSpan) > headerCount - row))
                    throw new ReportLayoutException($"表格“{tableObject.Name}”存在跨越重复表头与明细边界的RowSpan，当前不能安全分页，请调整合并范围。");
        LayoutRectangle bounds = CreateBounds(tableObject, bandTop);
        double rowsHeight = tableObject.Rows.Sum(row => Math.Max(0, row.Height));
        return new LayoutComponent
        {
            SourceName = tableObject.Name,
            ComponentKind = nameof(TableObject),
            // 商业模板偶尔保留过期的 TableObject.Height；实际行高总和更大时不能裁掉尾部行。
            Bounds = bounds with { Height = Math.Max(bounds.Height, rowsHeight) },
            Content = new TableLayoutContent
            {
                RepeatHeader = tableObject.RepeatHeader || tableObject.RepeatColumnHeaders,
                SplitRowSpans = tableObject.CanBreak,
                VerticalPagination = tableObject.VerticalPagination,
                HeaderRowCount = headerCount,
                HorizontalPagination = tableObject.HorizontalPagination,
                RepeatTextAcrossHorizontalSpans = tableObject.HorizontalPagination,
                HorizontalPageOrder = tableObject.PageOrder,
                WrappedGap = tableObject.WrappedGap,
                HasDynamicColumns = expansion?.HasDynamicColumns == true,
                ColumnWidths = tableObject.Columns.Select(column => column.Width).ToList(),
                Rows = CreateTableRows(tableObject, headerCount, options, expansion),
            },
        };
    }

    private static LayoutComponent CreateMatrix(MatrixObject matrixObject, double bandTop, ReportLayoutOptions options)
    {
        TableLayoutContent content = MatrixLayoutBuilder.Create(matrixObject, options);
        LayoutRectangle bounds = CreateBounds(matrixObject, bandTop);
        return new LayoutComponent
        {
            SourceName = matrixObject.Name,
            ComponentKind = nameof(MatrixObject),
            // 动态行数及显式列宽下限可以超过模板占位；只扩运行时矩形，后续分页及所有导出消费同一尺寸。
            Bounds = bounds with { Width = Math.Max(bounds.Width, content.ColumnWidths.Sum()), Height = Math.Max(bounds.Height, content.Rows.Sum(row => Math.Max(0, row.Height))) },
            Content = content,
        };
    }
    private static LayoutComponent CreateBarcode(BarcodeObject barcodeObject, double bandTop, ReportLayoutOptions options)
    {
        string value = ResolveText(barcodeObject.Value, barcodeObject.Expression, options);
        BarcodeLayoutContent content = ReportPrimitiveContentFactory.CreateBarcode(barcodeObject, value);
        if (options.EncodeBarcodeImage is not null && !string.IsNullOrWhiteSpace(value))
        {
            var image = options.EncodeBarcodeImage(barcodeObject, value);
            if (image?.StartsWith("data:image/png;base64,", StringComparison.Ordinal) == true)
            {
                content.EncodedImage = image;
                content.DiagnosticMessage = null;
            }
        }
        LayoutRectangle bounds = CreateBounds(barcodeObject, bandTop);
        if (BarcodeModuleMetrics.GetQrAutoSize(barcodeObject, content.MatrixSize) is { } size)
        {
            // 自动尺寸以实际编码后的模块数为准。绘制端只接收有效矩阵，静区仅平移起点，避免改变快照的编码内容。
            bounds = new(bounds.Left + size.Inset, bounds.Top + size.Inset, size.Side, size.Side);
        }

        return new LayoutComponent
        {
            SourceName = barcodeObject.Name,
            ComponentKind = nameof(BarcodeObject),
            Bounds = bounds,
            Content = content,
        };
    }

    private static LayoutComponent CreateChart(ChartObject chartObject, double bandTop, ReportLayoutOptions options)
    {
        List<ChartLayoutSeries> series = CreateChartSeries(chartObject, options);
        return new LayoutComponent
        {
            SourceName = chartObject.Name,
            ComponentKind = nameof(ChartObject),
            Bounds = CreateBounds(chartObject, bandTop),
            Content = new ChartLayoutContent
            {
                Title = chartObject.Title,
                Kind = chartObject.Kind,
                Series = series,
                // 保留首系列 Points，兼容尚未识别多系列的旧输出器和第三方调用方。
                Points = series.FirstOrDefault()?.Points.ToList() ?? [],
                DiagnosticMessage = series.Count == 0 ? CreateChartDiagnostic(chartObject, options) : null,
                ShowLegend = chartObject.ShowLegend,
                LegendPosition = chartObject.LegendPosition,
                CategoryAxisTitle = chartObject.CategoryAxisTitle,
                ValueAxisTitle = chartObject.ValueAxisTitle,
                ShowMajorGridLines = chartObject.ShowMajorGridLines,
                ShowMinorGridLines = chartObject.ShowMinorGridLines,
                ValueAxisMinimum = chartObject.ValueAxisMinimum,
                ValueAxisMaximum = chartObject.ValueAxisMaximum,
                ValueAxisMajorUnit = chartObject.ValueAxisMajorUnit,
                ValueAxisMinorUnit = chartObject.ValueAxisMinorUnit,
                ValueAxisNumberFormat = chartObject.ValueAxisNumberFormat,
            },
        };
    }
    private static LayoutComponent CreateShape(ShapeObject source, double bandTop) => new()
    {
        SourceName = source.Name, ComponentKind = nameof(ShapeObject), Bounds = CreateBounds(source, bandTop),
        Content = ReportPrimitiveContentFactory.CreateShape(source),
    };

    private static LayoutComponent CreateCheckBox(CheckBoxObject source, double bandTop, ReportLayoutOptions options)
    {
        bool isChecked = source.IsChecked;
        string? key = DetailToggle.ReadKey(source, options.ExecutionContext.CurrentRow);
        if (!string.IsNullOrWhiteSpace(source.DetailBandName))
            isChecked = !DetailToggle.IsExpanded(options.ExecutionContext, source, key);
        else if (options.ResolveDisplayValue?.Invoke(source, options.ExecutionContext) is bool selected)
            isChecked = selected;
        else if (!string.IsNullOrWhiteSpace(source.Expression) && options.EvaluateExpression is not null)
        {
            object? value = options.EvaluateExpression(source.Expression, options.ExecutionContext);
            isChecked = value switch
            {
                bool boolean => boolean,
                byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
                    => Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0,
                _ => bool.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out bool parsed) && parsed,
            };
        }
        var content = ReportPrimitiveContentFactory.CreateCheckBox(source, isChecked);
        content.DetailKey = key;
        return new LayoutComponent
        {
            SourceName = source.Name,
            ComponentKind = nameof(CheckBoxObject),
            Bounds = CreateBounds(source, bandTop),
            Content = content,
        };
    }

    private static LayoutComponent CreateRichText(RichTextObject source, double bandTop, ReportLayoutOptions options)
    {
        Action<int, int, Exception>? fragmentFailure = options.RichTextExpressionFailure is null ? null
            : (ordinal, character, error) => options.RichTextExpressionFailure(source, (ordinal, character), error);
        string content = source.IsRtf
            ? ResolveRtfText(source, options, fragmentFailure)
            : ResolveText(source.Content, source.Expression, options, fragmentFailure);
        return new LayoutComponent
        {
            SourceName = source.Name,
            ComponentKind = nameof(RichTextObject),
            Bounds = CreateBounds(source, bandTop),
            Content = new RichTextLayoutContent
            {
                Content = content,
                IsHtml = source.IsHtml,
                IsRtf = source.IsRtf,
                OldBreakStyle = source.OldBreakStyle,
                ConvertRichText = source.ConvertRichText,
                KeepExpressionFormat = source.KeepExpressionFormat,
                PicturesInParagraph = source.PicturesInParagraph,
            },
        };
    }

    /// <summary>在不破坏 RTF 控制字和分组的前提下求值 RichObject 表达式。</summary>
    private static string ResolveRtfText(RichTextObject source, ReportLayoutOptions options, Action<int, int, Exception>? fragmentFailure)
    {
        if (!string.IsNullOrWhiteSpace(source.Expression))
        {
            object? value = options.EvaluateExpression is null
                ? source.Expression
                : options.EvaluateExpression(source.Expression, options.ExecutionContext);
            return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
        }
        if (options.EvaluateExpression is null || !source.Content.Contains('[', StringComparison.Ordinal)) return source.Content;
        if (source.Formats is null || source.Formats.Any(item => item is null))
            throw new ReportLayoutException("富文本表达式格式集合及其子项不能为空。");
        int ordinal = 0;
        return ReportRtfExpressionParser.Replace(source.Content, match =>
        {
            int current = ordinal++;
            try
            {
                object? evaluated = options.EvaluateExpression(match.Expression, options.ExecutionContext);
                ReportExpressionFormat? format = source.Formats.Count > current ? source.Formats[current] : source.Formats.FirstOrDefault();
                string value = ReportValueFormatResolver.Format(evaluated, format?.NumberFormat, format?.ValueFormat);
                string escaped = EscapeRtfText(value);
                // plain 仅重置当前分组中的字符样式；外层分组结束后原有格式会自然恢复。
                return source.KeepExpressionFormat ? escaped : $"{{\\plain {escaped}}}";
            }
            catch (Exception error) when (fragmentFailure is not null && CanObserveFailure(error))
            {
                fragmentFailure(current, match.Index, error);
                throw;
            }
        });
    }

    /// <summary>把表达式结果编码为安全 RTF 文本，防止反斜线、花括号和 Unicode 破坏模板结构。</summary>
    private static string EscapeRtfText(string value)
    {
        StringBuilder builder = new();
        foreach (char character in value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'))
        {
            switch (character)
            {
                case '\\': builder.Append(@"\\"); break;
                case '{': builder.Append(@"\{"); break;
                case '}': builder.Append(@"\}"); break;
                case '\n': builder.Append(@"\line "); break;
                default:
                    if (character <= 127) builder.Append(character);
                    else builder.Append(@"\u").Append(unchecked((short)character)).Append('?');
                    break;
            }
        }
        return builder.ToString();
    }
    private LayoutComponent CreateSubreport(SubreportObject subreportObject, double bandTop, ReportLayoutOptions options, int subreportDepth)
    {
        var (expandedComponents, dataPageHeight) = CreateInlineSubreportComponents(subreportObject, options, subreportDepth, out string? diagnosticMessage);
        var bounds = CreateBounds(subreportObject, bandTop);
        if (!string.IsNullOrWhiteSpace(subreportObject.ReportPageName) && expandedComponents.Count > 0)
        {
            // 内部页的占位框只给出起点和最小尺寸，后续带须避开实际展开的末行。
            bounds = bounds with
            {
                Height = Math.Max(bounds.Height, expandedComponents.Max(child => child.Bounds.Bottom)),
                Width = Math.Max(bounds.Width, expandedComponents.Max(child => child.Bounds.Right)),
            };
        }

        return new LayoutComponent
        {
            SourceName = subreportObject.Name,
            ComponentKind = nameof(SubreportObject),
            Bounds = bounds,
            Content = new SubreportLayoutContent
            {
                TemplateReference = subreportObject.TemplateReference,
                DataSourceName = subreportObject.DataSourceName,
                ExpandedComponents = expandedComponents,
                DataPageHeight = dataPageHeight,
                DiagnosticMessage = diagnosticMessage,
            },
        };
    }

    /// <summary>展开子报表，独立数据页保留分栏后的实际占高，静态内容继续按组件位置排列。</summary>
    /// <param name="subreportObject">本次展开的子报表定义。</param>
    /// <param name="options">当前行和子页解析策略。</param>
    /// <param name="subreportDepth">当前层数，超过限制时不再递归。</param>
    /// <param name="diagnosticMessage">无法加载、超过深度或没有内容时的诊断。</param>
    /// <returns>以子报表为原点的组件，以及独立数据页的毫米高度。静态片段没有独立带高。</returns>
    private (List<LayoutComponent> Components, double? DataPageHeight) CreateInlineSubreportComponents(
        SubreportObject subreportObject, ReportLayoutOptions options, int subreportDepth, out string? diagnosticMessage)
    {
        diagnosticMessage = null;

        ReportDocument? subreport = subreportObject.InlineReport ?? options.ResolveSubreport?.Invoke(subreportObject);

        if (subreport is null)
        {
            diagnosticMessage = "子报表组件已保存模板引用；未提供内联报表或外部模板解析结果。";
            return ([], null);
        }

        if (subreportDepth >= 3)
        {
            diagnosticMessage = "子报表嵌套超过 3 层，已停止展开以避免循环引用。";
            return ([], null);
        }

        ReportPage? page = subreport.Pages.FirstOrDefault();

        if (page is null)
        {
            diagnosticMessage = "内联子报表没有页面。";
            return ([], null);
        }

        // 有独立行的数据页复用正文规划。纯静态内联片段沿用外层当前行，不额外创建虚拟记录。
        if (!string.IsNullOrWhiteSpace(subreportObject.ReportPageName) &&
            page.Bands.Any(band => band.Kind == ReportBandKind.Data &&
                (!string.IsNullOrWhiteSpace(band.DataSourceName) || band.RowCount > 1)))
            return ReportLayoutEngine.LayoutSubreportPage(subreport, options, subreportDepth + 1, subreportObject.PrintOnParent);

        List<LayoutComponent> components = [];
        double bandTop = 0;

        foreach (ReportBand band in page.Bands)
        {
            foreach (ReportComponent component in band.Components)
            {
                components.Add(Create(component, bandTop, options, subreportDepth + 1));
            }

            bandTop += band.Height;
        }

        if (components.Count == 0)
        {
            diagnosticMessage = "内联子报表没有可渲染组件。";
        }

        return (components, null);
    }

    /// <summary>计算全部有效图表系列；旧 ValueExpression 自动转换成单一兼容系列。</summary>
    private static List<ChartLayoutSeries> CreateChartSeries(ChartObject chartObject, ReportLayoutOptions options)
    {
        IReadOnlyList<ChartSeriesDefinition> definitions = GetEffectiveChartSeries(chartObject);
        if (definitions.Count == 0) return ChartSeriesGrouping.StaticSeries(chartObject);
        // 只在观察启用时发现模板位置；与预检共用有效系列/分类继承规则，不按对象IndexOf猜重复系列下标。
        var references = options.ChartExpressionFailure is null ? null : ReportChartExpressionReferences.Find(chartObject);

        ReportDataRow? previousRow = options.ExecutionContext.CurrentRow;
        string? previousDataSourceName = options.ExecutionContext.CurrentDataSourceName;
        var previousFooter = options.ExecutionContext.FooterRows;
        List<ChartLayoutSeries> result = [];
        try
        {
            // 图表自己逐行取值。离开系列求值后恢复尾带行，以便紧随图表的页脚文字仍读本页末行。
            options.ExecutionContext.FooterRows = null;
            for (int definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
            {
                ChartSeriesDefinition definition = definitions[definitionIndex];
                ReportDataTable? table = ResolveChartTable(chartObject, definition, options);
                if (table is null) continue;
                // 分类与数值可能沿关系访问父表，必须与本系列实际记录同步源名，不能借外层Band或上一系列的源。
                options.ExecutionContext.CurrentDataSourceName = table.Name;
                string? categoryExpression = string.IsNullOrWhiteSpace(definition.CategoryExpression) ? chartObject.CategoryExpression : definition.CategoryExpression;
                ChartLayoutSeries series = new()
                {
                    Name = string.IsNullOrWhiteSpace(definition.Name) ? "系列" : definition.Name,
                    Kind = definition.Kind,
                    // 在布局层按原声明顺序固化调色板颜色，避免柱线组合图分组渲染后颜色索引重新从零开始。
                    Color = string.IsNullOrWhiteSpace(definition.Color) ? GetDefaultChartSeriesColor(definitionIndex) : definition.Color,
                    MarkerStyle = definition.MarkerStyle,
                };
                foreach (ReportDataRow row in ChartSeriesGrouping.Rows(definition, (previousDataSourceName, previousRow), table))
                {
                    options.ExecutionContext.CurrentRow = row;
                    string category;
                    object? rawValue;
                    string property = nameof(chartObject.FilterExpression);
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(chartObject.FilterExpression))
                        {
                            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                            if (options.EvaluateExpression?.Invoke(chartObject.FilterExpression, options.ExecutionContext) is not bool matches)
                                throw new ReportLayoutException($"图表 {chartObject.Name} 的筛选表达式必须返回布尔值。");
                            if (!matches) continue;
                        }
                        property = references?[definitionIndex * 2].Property ?? string.Empty;
                        category = Convert.ToString(ResolveText(string.Empty, categoryExpression, options), CultureInfo.CurrentCulture) ?? string.Empty;
                        property = references?[definitionIndex * 2 + 1].Property ?? string.Empty;
                        rawValue = options.EvaluateExpression is null ? definition.ValueExpression : options.EvaluateExpression(definition.ValueExpression, options.ExecutionContext);
                    }
                    catch (Exception error) when (options.ChartExpressionFailure is not null && CanObserveFailure(error))
                    {
                        options.ChartExpressionFailure(chartObject, property, error);
                        throw;
                    }
                    if (!TryConvertToDouble(rawValue, out double numericValue)) continue;
                    series.Points.Add(new ChartLayoutPoint { Category = string.IsNullOrWhiteSpace(category) ? $"#{series.Points.Count + 1}" : category,
                        Value = numericValue });
                }
                ChartSeriesGrouping.Apply(definition, series);
                if (series.Points.Count > 0) result.Add(series);
            }
        }
        finally
        {
            options.ExecutionContext.CurrentRow = previousRow;
            options.ExecutionContext.CurrentDataSourceName = previousDataSourceName;
            options.ExecutionContext.FooterRows = previousFooter;
        }
        return result;
    }

    /// <summary>按系列原始顺序返回稳定的跨导出器默认颜色。</summary>
    private static string GetDefaultChartSeriesColor(int index)
    {
        string[] palette = ["#4e79a7", "#f28e2b", "#e15759", "#76b7b2", "#59a14f", "#edc949", "#af7aa1", "#ff9da7"];
        return palette[Math.Abs(index) % palette.Length];
    }

    /// <summary>返回声明的有效系列，或把旧数值表达式包装为单系列。</summary>
    private static IReadOnlyList<ChartSeriesDefinition> GetEffectiveChartSeries(ChartObject chartObject)
        => ReportChartExpressionReferences.GetEffectiveSeries(chartObject);
    private static string? CreateChartDiagnostic(ChartObject chartObject, ReportLayoutOptions options)
    {
        if (ResolveChartTable(chartObject, options) is null)
        {
            return "图表未找到可用数据源。";
        }

        if (GetEffectiveChartSeries(chartObject).Count == 0)
        {
            return "图表未设置数值表达式。";
        }

        return null;
    }

    private static ReportDataTable? ResolveChartTable(ChartObject chartObject, ReportLayoutOptions options)
    {
        if (!string.IsNullOrWhiteSpace(chartObject.DataSourceName) && options.ExecutionContext.TryGetTable(chartObject.DataSourceName, out ReportDataTable? namedTable))
        {
            return namedTable;
        }

        return options.ExecutionContext.Tables.FirstOrDefault();
    }

    /// <summary>按系列覆盖、图表默认的优先级解析数据源，支持一个图表组合多个业务表。</summary>
    private static ReportDataTable? ResolveChartTable(ChartObject chartObject, ChartSeriesDefinition series, ReportLayoutOptions options)
    {
        string? dataSourceName = ReportChartExpressionReferences.GetRequestedDataSource(chartObject, series);
        if (!string.IsNullOrWhiteSpace(dataSourceName) && options.ExecutionContext.TryGetTable(dataSourceName, out ReportDataTable? namedTable)) return namedTable;
        return options.ExecutionContext.Tables.FirstOrDefault();
    }

    private static bool TryConvertToDouble(object? value, out double result)
    {
        if (value is null)
        {
            result = 0;
            return false;
        }

        return double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out result)
            || double.TryParse(Convert.ToString(value, CultureInfo.CurrentCulture), NumberStyles.Any, CultureInfo.CurrentCulture, out result);
    }

    /// <summary>物化普通表行并消除保留组内的嵌套声明；原始模型不变，各输出端共用有效行组。</summary>
    private List<TableLayoutRow> CreateTableRows(TableObject table, int headerCount, ReportLayoutOptions options, ManualTableExpansion? expansion)
    {
        List<TableLayoutRow> rows = [];
        int keepEnd = -1, atomicEnd = -1;
        for (int index = 0; index < table.Rows.Count; index++)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            TableRow row = table.Rows[index];
            if (row.KeepRows < 0) throw new ReportLayoutException($"表格“{table.Name}”第{index + 1}行KeepRows必须为非负整数。");
            int keep = index > keepEnd ? row.KeepRows : 0;
            if (keep > table.Rows.Count - index) throw new ReportLayoutException($"表格“{table.Name}”第{index + 1}行KeepRows超出剩余行数，当前不支持原生越界保留组的降级拆行。");
            if (table.RepeatHeader && index < headerCount && ((index > 0 && row.PageBreak) || keep > headerCount - index))
                throw new ReportLayoutException($"表格“{table.Name}”的行分页指令切开重复表头或跨越表头与明细边界，当前不能安全重复。");
            if (row.PageBreak && index <= atomicEnd)
                throw new ReportLayoutException($"表格“{table.Name}”第{index + 1}行PageBreak与RowSpan/KeepRows原子块冲突，当前不支持切开此行组。");
            if (keep > 1) keepEnd = index + keep - 1;
            int span = table.CanBreak ? 1 : row.Cells.Select(cell => Math.Max(1, cell.RowSpan)).DefaultIfEmpty(1).Max();
            atomicEnd = Math.Max(atomicEnd, Math.Max(index + span - 1, keepEnd));
            TableLayoutRow result = CreateTableRow(table, index, options, expansion);
            result.KeepRows = keep;
            rows.Add(result);
        }
        return rows;
    }

    private TableLayoutRow CreateTableRow(TableObject table, int index, ReportLayoutOptions options, ManualTableExpansion? expansion)
    {
        TableRow row = table.Rows[index];
        return new TableLayoutRow
        {
            Height = row.Height,
            MaximumHeight = row.MaxHeight,
            PageBreak = row.PageBreak,
            Cells = expansion is null ? row.Cells.Select(cell => CreateOwnedTableCell(table, cell, options)).ToList()
                : row.Cells.Select((cell, ordinal) => expansion.Render(index, ordinal, () => CreateOwnedTableCell(table, cell, options))).ToList(),
        };
    }

    /// <summary>普通Table的归属通知不进入共用Cell求值器，防止把Matrix角区误认作普通表格单元格。</summary>
    private TableLayoutCell CreateOwnedTableCell(TableObject table, TableCell cell, ReportLayoutOptions options)
    {
        try
        {
            var result = CreateTableCell(cell, options, table);
            if (cell.Components is { Count: 0 }) return result;
            if (cell.Components is null || !cell.Components.TrueForAll(TableCell.SupportsComponent))
                throw new ReportLayoutException($"表格“{table.Name}”单元格“{cell.Name}”仅支持内嵌普通文本、复选框、条码和字段图片。");

            // 数据行切换前复用普通组件求值、条件与样式管线。事件绑定仍为模板元数据，布局不解释脚本。
            var children = cell.Components.Select(child => Create(child, 0, options)).ToList();
            ApplyShiftMode(cell.Components, children);
            result.Components = children;
            return result;
        }
        catch (Exception error) when (options.TableCellFailure is not null && CanObserveFailure(error))
        {
            options.TableCellFailure(table, cell, error);
            throw;
        }
    }

    /// <summary>普通表格与原生Matrix角区共用的单次文本/类型/格式解析，禁止表达式标记完整保留。</summary>
    internal static TableLayoutCell CreateTableCell(TableCell cell, ReportLayoutOptions options, TableObject? owner = null,
        Action<int, int, Exception>? fragmentFailure = null)
    {
        if (cell.BorderSides?.GetValidationError() is string borderError) throw new ReportLayoutException(borderError);
        ResolvedTextValue resolved = default;
        // 单元格与文本共用纯值/混合文本解析；不能因新增显示配置重复求值或丢弃静态前缀。
        string display = ResolveText(new TextObject { Text = cell.Text, Expression = cell.Expression, NumberFormat = cell.NumberFormat,
            ValueFormat = cell.ValueFormat, AdditionalFormats = cell.AdditionalFormats, FormatString = cell.FormatString, AllowExpressions = cell.AllowExpressions }, options, out resolved,
            owner is not null && options.TableCellExpressionFailure is not null
                ? (ordinal, character, error) => options.TableCellExpressionFailure(owner, cell, (ordinal, character), error) : fragmentFailure);
        string? format = !string.IsNullOrWhiteSpace(cell.FormatString) ? cell.FormatString
            : resolved.ExcelFormat ?? (cell.NumberFormat is not null ? ReportNumberFormatResolver.ExcelFormat(cell.NumberFormat) : null);
        TableLayoutCell result = new()
        {
            Text = display,
            NumericValue = resolved.Numeric,
            DateTimeValue = resolved.Date,
            TimeSpanValue = resolved.Time,
            PreserveText = resolved.PreserveText,
            WordWrap = cell.WordWrap,
            CanBreak = cell.CanBreak,
            Padding = ReportPaddingGeometry.Copy(cell.Padding),
            ColumnSpan = cell.ColumnSpan,
            RowSpan = cell.RowSpan,
            FontFamily = cell.FontFamily,
            Foreground = cell.Foreground,
            Background = cell.Background,
            FontSize = cell.FontSize,
            Bold = cell.Bold,
            Italic = cell.Italic,
            FormatString = format,
            HorizontalAlignment = cell.HorizontalAlignment,
            VerticalAlignment = cell.VerticalAlignment,
            BorderLines = cell.BorderLines,
            BorderColor = cell.BorderColor,
            BorderWidth = cell.BorderWidth,
            BorderStyle = cell.BorderStyle,
            BorderSides = cell.BorderSides?.Clone(),
        };
        TableCellHighlightResolver.Apply(result, cell.ConditionalFormats, options,
            owner is not null && options.TableCellConditionFailure is not null
                ? (ordinal, failure) => options.TableCellConditionFailure(owner, cell, ordinal, failure) : null);
        return result;
    }

    private static LayoutRectangle CreateBounds(ReportComponent component, double bandTop)
    {
        return new LayoutRectangle(component.Left, bandTop + component.Top, component.Width, component.Height);
    }

    internal static string ResolveText(string text, string? expression, ReportLayoutOptions options, Action<int, int, Exception>? fragmentFailure = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            if (options.EvaluateExpression is null || !text.Contains('[', StringComparison.Ordinal)) return text;
            int ordinal = 0;
            // FRX 常使用“前缀 [数据源.字段] 后缀”的混合文本；逐段求值可保留静态内容。
            return ReportTextExpressionParser.Replace(text, "[", "]", match =>
            {
                int current = ordinal++;
                try { return Convert.ToString(options.EvaluateExpression($"[{match.InnerText}]", options.ExecutionContext), CultureInfo.CurrentCulture) ?? string.Empty; }
                catch (Exception error) when (fragmentFailure is not null && CanObserveFailure(error))
                {
                    fragmentFailure(current, match.Index, error);
                    throw;
                }
            });
        }

        object? value = options.EvaluateExpression is null
            ? expression
            : options.EvaluateExpression(expression, options.ExecutionContext);

        return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
    }

    /// <summary>按 FastReport 文本规则逐表达式处理零值和空值，并保留混合文本中的静态部分。</summary>
    private static string ResolveText(TextObject textObject, ReportLayoutOptions options)
        => ResolveText(textObject, options, out _);

    /// <summary>只求值一次，纯表达式保留真实数值；混合文本只格式化各值，不能合成为单个Office数值。</summary>
    private static string ResolveText(TextObject textObject, ReportLayoutOptions options, out ResolvedTextValue resolved,
        Action<int, int, Exception>? fragmentFailure = null)
    {
        resolved = new(null, null, null, textObject.NumberFormat is not null || textObject.ValueFormat is not null || !textObject.AllowExpressions);
        ReportValueFormatResolver.Validate(textObject.NumberFormat, textObject.ValueFormat);
        if (textObject.AdditionalFormats is null) throw new ReportLayoutException("后续表达式格式集合不能为null。");
        foreach (var format in textObject.AdditionalFormats)
            if (format is null || format.GetValidationError() is string)
                throw new ReportLayoutException(format?.GetValidationError() ?? "后续表达式格式项不能为null。");
        if (!textObject.AllowExpressions) return string.IsNullOrWhiteSpace(textObject.Expression) ? textObject.Text : textObject.Expression;
        if (options.ResolveDisplayValue?.Invoke(textObject, options.ExecutionContext) is string display)
        {
            // 空串也是明确的显示结果，不能回退到原表达式或把金额文本再当作公式。
            resolved = new(null, null, null, true);
            return display;
        }
        if (!string.IsNullOrWhiteSpace(textObject.Expression))
        {
            object? value = options.EvaluateExpression is null
                ? textObject.Expression
                : options.EvaluateExpression(textObject.Expression, options.ExecutionContext);
            return ResolvePureTextValue(value, textObject, options.EvaluateExpression is not null, out resolved);
        }

        (string open, string close) = ReportTextExpressionParser.ResolveDelimiters(textObject.Brackets);
        if (options.EvaluateExpression is null || !textObject.Text.Contains(open, StringComparison.Ordinal)) return textObject.Text;
        ResolvedTextValue inlineValue = new(null, null, null, true);
        int expressionIndex = 0;
        string result = ReportTextExpressionParser.Replace(textObject.Text, open, close,
            match =>
            {
                int fragmentIndex = expressionIndex;
                try
                {
                    object? value = options.EvaluateExpression($"[{match.InnerText}]", options.ExecutionContext);
                    int formatIndex = expressionIndex++;
                    return match.Index == 0 && match.Length == textObject.Text.Length
                        ? ResolvePureTextValue(value, textObject, true, out inlineValue) : ResolveTextValue(value, textObject, formatIndex);
                }
                catch (Exception error) when ((options.TextExpressionFailure is not null || fragmentFailure is not null) && CanObserveFailure(error))
                {
                    options.TextExpressionFailure?.Invoke(textObject, fragmentIndex, match.Index, error);
                    fragmentFailure?.Invoke(fragmentIndex, match.Index, error);
                    throw;
                }
            });
        resolved = inlineValue;
        return result;
    }

    /// <summary>纯表达式和只有一个占位的文本共用数值登记规则，隐藏/文本回退不发布数值。</summary>
    private static string ResolvePureTextValue(object? value, TextObject text, bool evaluated, out ResolvedTextValue resolved)
    {
        bool native = text.NumberFormat is not null || text.ValueFormat is not null;
        resolved = new(null, null, null, native || (evaluated && (value is null or DBNull or string or TimeOnly or TimeSpan)));
        string display = ResolveTextValue(value, text);
        if (!evaluated || display.Length == 0) return display;
        // 真/假显示文字不能被Excel猜数或当成公式；非bool的ToString回退也不套用日期/数字码。
        if (text.ValueFormat?.Kind == ReportValueFormatKind.Boolean) return display;
        if (value is TimeOnly clock)
        {
            string? format = !string.IsNullOrWhiteSpace(text.FormatString) ? text.FormatString : TimeExcelFormatResolver.ClockFormat(clock, text.ValueFormat);
            resolved = new(null, null, format, string.IsNullOrWhiteSpace(format)) { Time = clock.ToTimeSpan() };
            return display;
        }
        if (value is TimeSpan duration)
        {
            string? format = !string.IsNullOrWhiteSpace(text.FormatString) ? text.FormatString : TimeExcelFormatResolver.DurationFormat(duration, text.ValueFormat);
            resolved = new(null, null, format, string.IsNullOrWhiteSpace(format) || !TimeExcelFormatResolver.CanExport(duration)) { Time = duration };
            return display;
        }
        DateTime? date = value switch { DateTime actual => actual, DateTimeOffset offset => offset.DateTime, DateOnly day => day.ToDateTime(TimeOnly.MinValue), _ => null };
        if (date is DateTime actualDate)
        {
            string? displayFormat = text.ValueFormat?.Format;
            // DateOnly的空/默认格式为短日期；DateTimeOffset默认显示含偏移，不能当作DateTime的G丢掉后缀。
            if (string.IsNullOrEmpty(displayFormat) && value is DateOnly) displayFormat = "d";
            string? format = !string.IsNullOrWhiteSpace(text.FormatString) ? text.FormatString
                : value is DateTimeOffset && string.IsNullOrEmpty(displayFormat) ? null
                : DateExcelFormatResolver.ExcelFormat(displayFormat ?? "G", actualDate);
            resolved = new(null, actualDate, format, string.IsNullOrWhiteSpace(format) || actualDate.Year < 1900);
        }
        else if (native
            && ReportNumberFormatResolver.TryGetNumericValue(value, out double raw)
            && (!string.IsNullOrWhiteSpace(text.FormatString) || (text.NumberFormat is not null && ReportNumberFormatResolver.ExcelFormat(text.NumberFormat) is not null)))
        {
            string? format = !string.IsNullOrWhiteSpace(text.FormatString) ? text.FormatString : ReportNumberFormatResolver.ExcelFormat(text.NumberFormat!);
            resolved = new(raw, null, format, false);
        }
        return display;
    }

    /// <summary>一次表达式解析的显示/结构化边界；不是模板字段，也不修改源值。</summary>
    private readonly record struct ResolvedTextValue(double? Numeric, DateTime? Date, string? ExcelFormat, bool PreserveText)
    {
        /// <summary>时间/时长原值独立于日期与普通数字，不以显示文字反推。</summary>
        internal TimeSpan? Time { get; init; }
    }

    /// <summary>把单个表达式原始结果转换为可见文字，确保零值判断发生在格式化之前。</summary>
    private static string ResolveTextValue(object? value, TextObject textObject, int expressionIndex = 0)
    {
        if (value is null || value is DBNull) return textObject.NullValue;
        if (textObject.HideZeros && IsNumericZero(value)) return string.Empty;
        string displayValue = Convert.ToString(value, CultureInfo.CurrentCulture) ?? textObject.NullValue;
        if (!string.IsNullOrEmpty(textObject.HideValue) && string.Equals(displayValue, textObject.HideValue, StringComparison.Ordinal)) return string.Empty;
        ReportExpressionFormat? position = expressionIndex > 0 && expressionIndex <= textObject.AdditionalFormats.Count ? textObject.AdditionalFormats[expressionIndex - 1] : null;
        ReportNumberFormat? number = position is null ? textObject.NumberFormat : position.NumberFormat;
        ReportValueFormat? format = position is null ? textObject.ValueFormat : position.ValueFormat;
        return number is not null || format is not null ? ReportValueFormatResolver.Format(value, number, format) : displayValue;
    }

    /// <summary>判断运行时值是否为数值零，不把布尔值和字符串误判为零。</summary>
    private static bool IsNumericZero(object value) => value switch
    {
        byte number => number == 0,
        sbyte number => number == 0,
        short number => number == 0,
        ushort number => number == 0,
        int number => number == 0,
        uint number => number == 0,
        long number => number == 0,
        ulong number => number == 0,
        float number => number == 0,
        double number => number == 0,
        decimal number => number == 0,
        _ => false,
    };
}
