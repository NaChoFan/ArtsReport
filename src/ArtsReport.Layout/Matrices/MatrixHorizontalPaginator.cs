namespace ArtsReport.Layout;

/// <summary>Table/Matrix唯一完整列切片入口；复用已求值数据，不重算表达式或聚合。</summary>
internal static class MatrixHorizontalPaginator
{
    /// <summary>生成先左后右的独立片段；纸面放不下标题及至少一列时明确失败，不压缩或无限换页。</summary>
    public static IReadOnlyList<TableLayoutContent> Split(TableLayoutContent table, double totalWidth, double availableWidth, CancellationToken cancellationToken)
        => Split(table, totalWidth, new TablePanelWidths(availableWidth, availableWidth), cancellationToken);

    /// <summary>普通Table首个面板扣除Left，后续面板可用全宽；Matrix便捷入口保持已有相同宽度策略。</summary>
    public static IReadOnlyList<TableLayoutContent> Split(TableLayoutContent table, double totalWidth, TablePanelWidths panelWidths, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<double> widths = table.ResolveColumnWidths(totalWidth);
        int headers = Math.Clamp(table.HeaderColumnCount, 0, widths.Count);
        double headerWidth = widths.Take(headers).Sum();
        bool headerOnlyFirst = headers > 0 && headers < widths.Count && GetDirective(table, headers).PageBreak;
        if (!double.IsFinite(panelWidths.First) || !double.IsFinite(panelWidths.Continuation)
            || (headerOnlyFirst ? panelWidths.First < headerWidth : panelWidths.First <= headerWidth)
            || panelWidths.Continuation <= headerWidth || headers == widths.Count)
            throw new ReportLayoutException("Table/Matrix横向分页区域放不下固定列和至少一个后续列，请增大纸面或减小列宽。");
        List<TableLayoutContent> panels = [];
        if (table.SplitRowSpans)
            foreach (var row in table.Rows) row.SharedHeight ??= new() { Value = row.Height };
        var positions = TableLayoutPositioner.PlaceCells(table, widths.Count, cancellationToken);
        // 首个明细列显式换页时先输出完整重复列；后续循环从该明细列开始，首列标志不再额外生成空页。
        if (headerOnlyFirst) AddPanel(headers, headers);
        int start = headers;
        while (start < widths.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int end = start;
            double used = headerWidth;
            double availableWidth = panels.Count == 0 ? panelWidths.First : panelWidths.Continuation;
            while (end < widths.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TableLayoutColumn directive = GetDirective(table, end);
                if (end > start && directive.PageBreak) break;
                int block = Math.Max(1, directive.KeepColumns);
                if (block > widths.Count - end) throw new ReportLayoutException("KeepColumns超出剩余逻辑列数，不能安全分页。");
                double blockWidth = 0;
                for (int offset = 0; offset < block; offset++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (offset > 0 && GetDirective(table, end + offset).PageBreak)
                        throw new ReportLayoutException("列前换页与KeepColumns保留组冲突。");
                    blockWidth += widths[end + offset];
                }
                if (used + blockWidth > availableWidth + .000001) break;
                used += blockWidth; end += block;
            }
            if (end == start) throw new ReportLayoutException("Table/Matrix单列或KeepColumns完整列组超过横向分页可用宽度，请增大纸面或减小列宽。");
            AddPanel(start, end);
            start = end;
        }
        return panels;

        // 已消费的指令不复制到物化面板，防止导出或后续纵向克隆再次触发行列切片。
        void AddPanel(int from, int to)
        {
            TableLayoutContent panel = new() { IsMatrix = table.IsMatrix, RepeatHeader = table.RepeatHeader, HeaderRowCount = table.HeaderRowCount, HeaderColumnCount = headers,
                SplitRowSpans = table.SplitRowSpans,
                VerticalPagination = table.VerticalPagination,
                HorizontalPageOrder = table.HorizontalPageOrder, RepeatTextAcrossHorizontalSpans = table.RepeatTextAcrossHorizontalSpans,
                ColumnWidths = widths.Take(headers).Concat(widths.Skip(from).Take(to - from)).ToList(), PreserveColumnWidths = table.PreserveColumnWidths };
            for (int row = 0; row < table.Rows.Count; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                panel.Rows.Add(SliceRow(table.Rows[row], positions[row], (headers, from, to, table.IsHeaderRow(row) || table.RepeatTextAcrossHorizontalSpans, widths), cancellationToken));
            }
            panels.Add(panel);
        }
    }

    /// <summary>旧布局及Matrix没有普通表列指令时使用不可变的无指令值，不制造隐式分组。</summary>
    private static TableLayoutColumn GetDirective(TableLayoutContent table, int index)
        => index < table.ColumnPagination.Count ? table.ColumnPagination[index] : NoDirective;

    private static readonly TableLayoutColumn NoDirective = new();

    /// <summary>保留两段选中列的交集，多级表头跨片重复文字；正文跨片仅保留原锚点的值，不重复数值。</summary>
    private static TableLayoutRow SliceRow(TableLayoutRow source, IReadOnlyList<(TableLayoutCell Cell, int Column)> positions,
        (int Headers, int Start, int End, bool HeaderRow, IReadOnlyList<double> Widths) panel, CancellationToken cancellationToken)
    {
        TableLayoutRow result = new() { Height = source.Height, MaximumHeight = source.MaximumHeight, SharedHeight = source.SharedHeight, PageBreak = source.PageBreak, KeepRows = source.KeepRows };
        foreach (var position in positions)
        {
            // 宽表可能只有一行却包含数万格，不能只在行边界响应取消。
            cancellationToken.ThrowIfCancellationRequested();
            TableLayoutCell cell = position.Cell;
            int column = position.Column;
            int cellEnd = column + Math.Max(1, cell.ColumnSpan);
            AddIntersection(0, panel.Headers);
            AddIntersection(panel.Start, panel.End);

            void AddIntersection(int from, int to)
            {
                int left = Math.Max(column, from), right = Math.Min(cellEnd, to);
                if (right <= left) return;
                bool keepValue = panel.HeaderRow || left == column;
                var copied = cell.CloneForPagination();
                copied.ColumnSpan = right - left;
                copied.RowSpan = Math.Max(1, cell.RowSpan);
                if (cell.Components.Count > 0 && (left != column || right != cellEnd))
                {
                    double offset = panel.Widths.Skip(column).Take(left - column).Sum();
                    double width = panel.Widths.Skip(left).Take(right - left).Sum();
                    TableCellComponentLayout.Slice(copied, true, (left == column ? null : offset, right == cellEnd ? null : offset + width),
                        cancellationToken);
                }
                if (!keepValue)
                {
                    copied.Text = string.Empty;
                    copied.NumericValue = null;
                    copied.DateTimeValue = null;
                    copied.TimeSpanValue = null;
                    copied.PreserveText = true;
                }
                result.Cells.Add(copied);
            }
        }
        return result;
    }

}

/// <summary>统一切列入口的首段与后续可用毫米宽度；值语义避免修改调用方分页配置。</summary>
internal readonly record struct TablePanelWidths(double First, double Continuation);
