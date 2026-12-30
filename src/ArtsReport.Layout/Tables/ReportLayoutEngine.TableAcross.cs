using ArtsReport.Core;

namespace ArtsReport.Layout;

public sealed partial class ReportLayoutEngine
{
    /// <summary>宽表与图片矩阵先决定纵向原子片段，再依次输出其全部横向面板，不事后重排已绑定页码的页面。</summary>
    private bool LayoutTableAcrossThenDown(
        (BandLayoutPlan Plan, LayoutBand Band, LayoutComponent Source, IReadOnlyList<TableLayoutContent> Panels) request,
        BandPaginationContext pagination, ReportLayoutOptions options)
    {
        var (plan, sourceBand, source, panels) = request;
        var table = (TableLayoutContent)source.Content!;
        TableRowSpanBreakMode spanMode = table.SplitRowSpans ? TableRowSpanBreakMode.All : TableRowSpanBreakMode.Atomic;
        // 各横向面板来自同一套行。分片只克隆当前面板的列定义，不再复制又丢弃整张宽表的列和分页指令。
        double tableHeight = table.Rows.Sum(row => row.Height);
        var prepared = panels.Select(panel =>
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            var bounds = source.Bounds with { Width = panel.ColumnWidths.Sum(), Height = tableHeight };
            var component = source.CopyAt(bounds, panel);
            return (Source: component, Slicer: CreateTableRowSpanSlicer(component, options));
        }).ToArray();
        int headerCount = table.RepeatHeader ? Math.Clamp(table.HeaderRowCount, 0, table.Rows.Count) : 0;
        double headerHeight = GetRowsHeight(table.Rows, 0, headerCount - 1);
        int rowIndex = 0; bool firstVertical = true; bool emitted = false;
        double offset = Math.Max(0, source.Bounds.Top - sourceBand.Bounds.Top);
        double freshHeight = pagination.ContentBottom - pagination.ContentTop - plan.RepeatGroupHeaders.Sum(header => Math.Max(0, header.Height));
        while (rowIndex < table.Rows.Count)
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            double tableTop = firstVertical ? offset : 0;
            double repeatedHeight = firstVertical ? 0 : headerHeight;
            int partStart = rowIndex;
            int firstBlockEnd = GetMergedRowBlockEnd(table.Rows, rowIndex, GetFirstTableBlockMinimum(table, rowIndex, headerCount), spanMode);
            double firstBlockHeight = GetRowsHeight(table.Rows, rowIndex, firstBlockEnd);
            double minimumHeight = repeatedHeight + firstBlockHeight;
            if (table.VerticalPagination && minimumHeight + tableTop > freshHeight + .000001) throw new ReportLayoutException("宽Table的新页放不下完整表头与原子明细块，请调整纸面或行高。");
            if (table.VerticalPagination && !emitted && minimumHeight + tableTop > pagination.ContentBottom - pagination.CursorY + .000001 && pagination.HasBodyContent)
                AdvanceTableContainer(plan, pagination, options, null);
            double available = Math.Min(freshHeight, pagination.ContentBottom - pagination.CursorY) - tableTop;
            List<int> selected = firstVertical ? [] : Enumerable.Range(0, headerCount).ToList();
            double used = repeatedHeight;
            while (rowIndex < table.Rows.Count)
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (rowIndex > partStart && table.Rows[rowIndex].PageBreak) break;
                // 首块在容量检查时已测算。跨行拆分可能调整后续行高，后续块仍取即时值。
                int end = rowIndex == partStart ? firstBlockEnd
                    : GetMergedRowBlockEnd(table.Rows, rowIndex, GetFirstTableBlockMinimum(table, rowIndex, headerCount), spanMode);
                double height = rowIndex == partStart ? firstBlockHeight : GetRowsHeight(table.Rows, rowIndex, end);
                if (table.VerticalPagination && used + height > available + .000001) break;
                selected.AddRange(Enumerable.Range(rowIndex, end - rowIndex + 1)); used += height; rowIndex = end + 1;
            }
            if (selected.Count == (firstVertical ? 0 : headerCount)) throw new ReportLayoutException("宽Table分页未能放置明细，已停止以避免无限换页。");
            double rowTop = pagination.CursorY + tableTop;
            for (int panelIndex = 0; panelIndex < panels.Count; panelIndex++)
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (emitted) AdvanceTableContainer(plan, pagination, options, null);
                var panel = panels[panelIndex];
                var rows = prepared[panelIndex].Slicer is { } slicer
                    ? (firstVertical ? [] : panel.Rows.Take(headerCount).Select(row => CloneHorizontalTableRow(row, options.RuntimeCancellationToken)))
                        .Concat(slicer.Slice(partStart, rowIndex)).ToList()
                    : selected.Select(index => CloneHorizontalTableRow(panel.Rows[index], options.RuntimeCancellationToken)).ToList();
                double left = panelIndex == 0 ? source.Bounds.Left : pagination.ContentLeft;
                // 矩阵同一条横向纸带的第一行保持齐平。前页的报表标题不重印，仍保留它占用的高度。
                double top = table.IsMatrix ? Math.Max(rowTop, pagination.CursorY) : pagination.CursorY + tableTop;
                var component = CloneTableComponent(prepared[panelIndex].Source, left, top, rows, used);
                var band = new LayoutBand { SourceName = sourceBand.SourceName, Kind = sourceBand.Kind,
                    Bounds = sourceBand.Bounds with { Top = pagination.CursorY, Height = top - pagination.CursorY + used }, Components = [component] };
                // 前置标题归属首个片段。若分页器已提前换页，按当前正文起点平移，不能复用上一页的绝对纵坐标。
                if (firstVertical && panelIndex == 0 && sourceBand.Components.Count > 1)
                {
                    foreach (var title in sourceBand.Components.Where(item => item != source))
                        band.Components.Add(title.CopyAt(title.Bounds with { Top = pagination.CursorY + title.Bounds.Top - sourceBand.Bounds.Top }));
                }
                pagination.AddBand(plan.Band, band, plan); pagination.CursorY += band.Bounds.Height;
                if (plan.Band.Kind == ReportBandKind.Data && plan.DataRow is not null) pagination.AddPageDataRow(plan.DataRow);
                emitted = true;
            }
            firstVertical = false;
            // 下一纵向带必须在新页的完整容量下规划；保持实际页生成顺序，页眉页脚读取的页号不会被事后交换。
            if (rowIndex < table.Rows.Count) { AdvanceTableContainer(plan, pagination, options, null); emitted = false; }
        }
        return true;
    }

    /// <summary>单行可能有大量格子，分页快照克隆也须在格边界响应取消，不只在页或行循环边界检查。</summary>
    private static TableLayoutRow CloneHorizontalTableRow(TableLayoutRow source, CancellationToken cancellationToken)
        => source.CloneForPagination(cancellationToken);
}
