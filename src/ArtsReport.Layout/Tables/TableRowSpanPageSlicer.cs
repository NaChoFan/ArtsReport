namespace ArtsReport.Layout;

/// <summary>统一裁剪跨行锚点：Matrix父标题重复全文，普通可拆表接续剩余文本；源模型与已输出片段只读。</summary>
internal sealed class TableRowSpanPageSlicer
{
    private readonly TableLayoutContent _table;
    private readonly LayoutComponent _component;
    private readonly ReportLayoutOptions _options;
    private readonly bool _matrixOnly;
    private readonly IReadOnlyList<double> _widths;
    private readonly List<List<(TableLayoutCell Cell, int Column)>> _positions;
    private readonly Dictionary<int, List<(TableLayoutCell Cell, int Column, int Row)>> _anchors = [];
    private readonly Dictionary<(int Row, int Column), string> _tails = [];
    private readonly HashSet<(int Row, int Column)> _valuesEmitted = [];

    /// <summary>每个源面板只构建一次逻辑位置与锚点索引；分页过程中续页只二分查找，不重新执行表达式。</summary>
    internal TableRowSpanPageSlicer(LayoutComponent component, ReportLayoutOptions options, bool matrixOnly)
    {
        _component = component; _options = options; _matrixOnly = matrixOnly;
        _table = (TableLayoutContent)component.Content!;
        _widths = _table.ResolveColumnWidths(component.Bounds.Width);
        _positions = TableLayoutPositioner.PlaceCells(_table, _widths.Count, options.RuntimeCancellationToken);
        for (int row = 0; row < _positions.Count; row++)
            foreach (var position in _positions[row])
            {
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (position.Cell.RowSpan <= 1 || (matrixOnly && !position.Cell.MatrixParentHeader)) continue;
                if (!_anchors.TryGetValue(position.Column, out var anchors)) _anchors[position.Column] = anchors = [];
                anchors.Add((position.Cell, position.Column, row));
            }
    }

    /// <summary>按顺序复制连续源行，续页首行补锚点；未来行高可以补差，已物化片段的行高和边框不共享。</summary>
    internal List<TableLayoutRow> Slice(int start, int end)
    {
        List<TableLayoutRow> result = [];
        for (int row = start; row < end; row++)
        {
            _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            var cells = _positions[row].Select(position => (position.Cell, position.Column, Row: row)).ToList();
            if (row == start)
            {
                foreach (var anchors in _anchors.Values)
                {
                    _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                    int index = FindPreviousAnchor(anchors, start);
                    if (index >= 0 && anchors[index].Row + anchors[index].Cell.RowSpan > start) cells.Add(anchors[index]);
                }
                cells.Sort((left, right) => left.Column.CompareTo(right.Column));
            }
            TableLayoutRow copy = new() { Height = _table.Rows[row].Height, PageBreak = _table.Rows[row].PageBreak, KeepRows = _table.Rows[row].KeepRows };
            foreach (var position in cells)
            {
                _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                var cell = position.Cell.CloneForPagination();
                int remaining = Math.Max(1, cell.RowSpan) - (row - position.Row);
                if (_matrixOnly && !cell.MatrixParentHeader && remaining > end - row)
                    throw new ReportLayoutException("普通跨行单元格不能在Matrix父标题续页边界裁剪。");
                cell.RowSpan = Math.Min(remaining, end - row);
                if (!_matrixOnly && (remaining > end - row || _tails.ContainsKey((position.Row, position.Column))))
                    SplitCell(cell, position, row, end);
                copy.Cells.Add(cell);
            }
            result.Add(copy);
        }
        return result;
    }

    /// <summary>正文按已求值结果接续；类型值只在完整显示它的首个片段保留一次，防止导出把同一金额重复累加。</summary>
    private void SplitCell(TableLayoutCell copy, (TableLayoutCell Cell, int Column, int Row) origin, int row, int end)
    {
        var key = (origin.Row, origin.Column);
        copy.Text = _tails.TryGetValue(key, out var tail) ? tail : origin.Cell.Text;
        double width = _widths.Skip(origin.Column).Take(Math.Max(1, copy.ColumnSpan)).Sum();
        double height = _table.Rows.Skip(row).Take(copy.RowSpan).Sum(item => Math.Max(0, item.Height));
        bool continues = origin.Row + origin.Cell.RowSpan > end;
        if (copy.Components.Count > 0)
        {
            double offset = _table.Rows.Skip(origin.Row).Take(row - origin.Row).Sum(item => Math.Max(0, item.Height));
            TableCellComponentLayout.Slice(copy, false, (row == origin.Row ? null : offset, continues ? offset + height : null),
                _options.RuntimeCancellationToken);
        }
        var split = TableCellTextMeasurement.SplitText(copy, _component, _options, (width, height));
        if (!continues && split.Tail.Length > 0)
            throw new ReportLayoutException("合并格末片段仍放不下剩余文字，需要行内拆分；请增大行高或纸面。");
        bool typed = copy.NumericValue is not null || copy.DateTimeValue is not null || copy.TimeSpanValue is not null;
        if (typed && split.Head.Length > 0 && split.Tail.Length > 0)
            throw new ReportLayoutException("类型值的显示文字需要跨行内分段，当前不能在保留原值的同时安全拆分；请增大列宽或行高。");
        copy.Text = split.Head;
        if (_valuesEmitted.Contains(key) || (split.Head.Length == 0 && origin.Cell.Text.Length > 0))
        {
            copy.NumericValue = null; copy.DateTimeValue = null; copy.TimeSpanValue = null; copy.PreserveText = true;
        }
        else if (split.Tail.Length > 0) copy.PreserveText = true;
        // 也记录未显式持有NumericValue的文字锚点，避免续页的“123”被Excel再次猜测为另一笔数字。
        if (split.Head.Length > 0 || origin.Cell.Text.Length == 0) _valuesEmitted.Add(key);
        if (!continues) return;
        string remainingText = copy.CanBreak ? split.Tail : origin.Cell.Text;
        _tails[key] = remainingText;
        if (remainingText.Length == 0) return;
        var remainder = origin.Cell.CloneForPagination(); remainder.Text = remainingText;
        // 续页补差只计算尚未容纳的文字，子对象按原格坐标归属一次，不能重复撑高剩余行。
        remainder.Components = [];
        int last = origin.Row + origin.Cell.RowSpan - 1;
        double required = TableCellTextMeasurement.RequiredHeight(remainder, width, _component, _options);
        double available = _table.Rows.Skip(end).Take(last - end + 1).Sum(item => Math.Max(0, item.Height));
        // 与原生跨页补差一致，只增长尚未输出的最后一行；宽表规划期共享几何让其他面板观察到相同高度。
        if (required > available)
        {
            double adjusted = _table.Rows[last].Height + required - available;
            if (!double.IsFinite(adjusted)) throw new ReportLayoutException("合并格续页行高补差超出有限数值范围。");
            if (_table.Rows[last].MaximumHeight is { } maximum && adjusted > maximum + .000001)
                throw new ReportLayoutException("合并格续页文字补差超过源行MaxHeight上限，请调整行高约束或允许更大的纸面。");
            _table.Rows[last].Height = adjusted;
        }
    }

    /// <summary>同一逻辑起始列的锚点按行有序且不重叠，查找续页之前最近的有效锚点。</summary>
    private static int FindPreviousAnchor(List<(TableLayoutCell Cell, int Column, int Row)> anchors, int start)
    {
        int left = 0, right = anchors.Count;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (anchors[middle].Row < start) left = middle + 1; else right = middle;
        }
        return left - 1;
    }
}
