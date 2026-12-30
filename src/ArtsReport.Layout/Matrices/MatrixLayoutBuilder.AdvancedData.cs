using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>一次排版中的并列轴及交互状态。次轴只共用经过过滤的明细、不改变原列轴的合计范围。</summary>
    private sealed class AdvancedMatrixData
    {
        private readonly MatrixObject _matrix;
        private readonly MatrixAdvancedOptions _settings;
        private readonly ReportLayoutOptions _options;
        private readonly MatrixDimensionDefinition[] _secondary;
        private readonly Dictionary<string, DimensionKey> _keys = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Row, string Column), AggregateBucket> _buckets = [];
        private readonly Dictionary<string, List<double>> _trend = new(StringComparer.Ordinal);
        private readonly HashSet<string> _sortMembers = new(StringComparer.Ordinal);
        private int _secondaryCount;

        /// <summary>固定本次准备的显示及分组规则，防止越界设置造成静默错算。</summary>
        /// <param name="matrix">包含主轴及指标的原始矩阵。</param>
        /// <param name="settings">高级矩阵声明。</param>
        /// <param name="options">当前布局会话。</param>
        internal AdvancedMatrixData(MatrixObject matrix, MatrixAdvancedOptions settings, ReportLayoutOptions options)
        {
            _matrix = matrix;
            _settings = settings;
            _options = options;
            _secondary = string.IsNullOrWhiteSpace(settings.SecondaryExpression) ? [] :
                [new MatrixDimensionDefinition { Expression = settings.SecondaryExpression, SortDirection = ReportSortDirection.Descending, SortByTotal = true }];
            if (settings.TopCount is < 0 or > 10000 || !double.IsFinite(settings.WrappedGap) || settings.WrappedGap < 0
                || !double.IsFinite(settings.TrendHeight) || settings.TrendHeight <= 0)
                throw new ReportLayoutException($"矩阵“{matrix.Name}”的排名、折行间距或趋势行高无效。");
            if ((_secondary.Length != 0 || settings.ShowTrend || settings.ShowProgress) &&
                (!matrix.SteppedRows || matrix.RowMeasures.Count != 0 || matrix.ColumnComparisons.Count != 0 ||
                    _secondary.Length != 0 && (settings.ShowTrend || settings.ShowProgress)))
                throw new ReportLayoutException($"矩阵“{matrix.Name}”的并列分组或图形指标要求独立的两层阶梯行和单指标。");
        }

        /// <summary>沿主轴的原始记录收集有序趋势或第二列轴的稀疏聚合。同一条记录只计算一次指标表达式。</summary>
        /// <param name="row">当前行键。</param>
        /// <param name="column">第一列轴的键。</param>
        /// <param name="value">已验证的字段值或计数。</param>
        internal void Observe(DimensionKey row, DimensionKey column, double? value)
        {
            if (_settings.AllowSort && _options.MatrixPreview?.SortChoice(_matrix, false) is { } order
                && order.Key.StartsWith("parent:", StringComparison.Ordinal) && order.Key.AsSpan(7).SequenceEqual(row.Values[0]))
                _sortMembers.Add(row.Id);
            if (_settings.ShowTrend && value is { } number)
            {
                if (!_trend.TryGetValue(column.Id, out var points)) _trend[column.Id] = points = [];
                points.Add(number);
            }
            if (_secondary.Length == 0) return;
            var secondary = EvaluateKey(_secondary, _matrix, _options, ["Advanced/SecondaryExpression"]);
            _keys.TryAdd(secondary.Id, secondary);
            var key = (row.Id, secondary.Id);
            if (!_buckets.TryGetValue(key, out var bucket)) _buckets[key] = bucket = new AggregateBucket();
            bucket.Add(value, _matrix.AggregateKind);
        }

        /// <summary>点击标题后按选定行或列中的真实聚合重排另一轴。保留父路径，原设计排序方向不变。</summary>
        /// <param name="keys">需要重新排列的分组键。</param>
        /// <param name="dimensions">设计时的分组定义。</param>
        /// <param name="buckets">主轴的全部明细聚合。</param>
        /// <param name="byRows">为真表示点击列标题后排行。</param>
        /// <returns>本轮已按预览的排序请求处理时为真。</returns>
        internal bool Sort(List<DimensionKey> keys, List<MatrixDimensionDefinition> dimensions,
            Dictionary<(string Row, string Column), AggregateBucket> buckets, bool byRows)
        {
            if (!_settings.AllowSort || _options.MatrixPreview?.SortChoice(_matrix, byRows) is not { } choice) return false;
            var sort = dimensions.Select((item, index) => new MatrixDimensionDefinition
            {
                Expression = item.Expression, SortByTotal = choice.Key != "label",
                SortDirection = choice.Key == "label" && index > 0 ? item.SortDirection
                    : choice.Descending ? ReportSortDirection.Descending : ReportSortDirection.Ascending,
            }).ToArray();
            var values = choice.Key is "" or "label" ? buckets : buckets.Where(item =>
            {
                _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                return (byRows ? item.Key.Column : item.Key.Row) == choice.Key || !byRows && _sortMembers.Contains(item.Key.Row);
            }).ToDictionary(item => item.Key, item => item.Value);
            SortKeys(keys, sort, values, _matrix.AggregateKind, byRows, _options.RuntimeCancellationToken);
            return true;
        }

        /// <summary>在行标题合并之前添加选定的次轴数据、占比和预览命令，再按分组可见性去除折叠的明细。</summary>
        /// <param name="table">主轴输出的逻辑网格。</param>
        /// <param name="dimensions">行维度定义。</param>
        /// <param name="rows">按本次预览顺序排列的行键。</param>
        /// <param name="columns">主轴的列键。</param>
        internal void Apply(TableLayoutContent table, List<MatrixDimensionDefinition> dimensions,
            List<DimensionKey> rows, List<DimensionKey> columns)
        {
            if (_settings.Wrapped)
            {
                table.HasDynamicColumns = true;
                table.HorizontalPagination = true;
                table.HorizontalPageOrder = ReportTablePageOrder.Wrapped;
                table.WrappedGap = _settings.WrappedGap;
            }
            if (!_settings.AllowSort && !_settings.AllowColumnCollapse && !_settings.AllowRowCollapse && !_settings.CollapseChildren
                && !_settings.ShowItemCount && !_settings.NumberChildren && !_settings.ShowProgress && !_settings.ShowTrend && _secondary.Length == 0) return;
            if (table.HeaderRowCount != 1 || _matrix.RowMeasures.Count != 0 || _matrix.ColumnComparisons.Count != 0)
                throw new ReportLayoutException($"矩阵“{_matrix.Name}”的高级交互需要单层列、单指标且不能添加比较列。");
            if ((_settings.ShowProgress || _settings.ShowTrend) && !_matrix.ShowColumnTotals)
                throw new ReportLayoutException($"矩阵“{_matrix.Name}”的趋势或占比需要显示总计行。");
            if (_secondary.Length != 0) AddSecondary(table, dimensions, rows);
            if (_settings.ShowTrend) _orderedTrends = columns.Select(key => _trend.GetValueOrDefault(key.Id)).ToArray();
            var preview = _options.MatrixPreview;
            var header = table.Rows[0].Cells;
            int left = table.HeaderColumnCount;
            int firstData = 0;
            for (int used = 0; used < left; firstData++) used += header[firstData].ColumnSpan;
            for (int i = 0; i < columns.Count; i++) SortButton(header[firstData + i], true, columns[i].Id);
            bool collapseColumns = _settings.AllowColumnCollapse && _secondary.Length == 0 && _matrix.ShowRowTotals && !_settings.ShowTrend;
            if (_matrix.ShowRowTotals)
            {
                // 在同一合计格同时提供折叠和排序时，行总额排序入口放在左上角，两个命令互不覆盖。
                if (collapseColumns && _settings.AllowSort && preview is not null) header[0].Text += " ∑";
                SortButton(collapseColumns ? header[0] : header[^1], true, "");
            }
            var original = table.Rows;
            int end = original.Count - (_matrix.ShowColumnTotals ? 1 : 0);
            int key = 0, start = 1;
            var result = new List<TableLayoutRow> { original[0] };
            bool all = preview?.Visible(_matrix, "rows", true) ?? true;
            for (int i = 1; i < end; i++)
            {
                _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                var row = original[i];
                if (row.MatrixSubtotalLevel == 0)
                {
                    string group = "parent:" + row.MatrixRowHeaderPath![0];
                    bool visible = preview?.Visible(_matrix, group, !_settings.CollapseChildren) ?? !_settings.CollapseChildren;
                    var title = _matrix.SteppedRows || !visible || i == start ? row.Cells[0] : original[start].Cells[0];
                    if (_settings.ShowItemCount) title.Text += $" ({i - start})";
                    if (_settings.AllowRowCollapse) Toggle(title, group, visible);
                    if (!_matrix.SteppedRows) SortButton(row.Cells[left - 1], false, group);
                    else if (!_settings.AllowRowCollapse) SortButton(title, false, group);
                    else if (_matrix.ShowRowTotals) SortButton(row.Cells[^1], false, group);
                    if (all && visible)
                        for (int child = start; child < i; child++) result.Add(original[child]);
                    if (all) result.Add(row);
                    start = i + 1;
                    continue;
                }
                if (row.MatrixSubtotalLevel is not null || key >= rows.Count)
                    throw new ReportLayoutException($"矩阵“{_matrix.Name}”的高级行树最多支持一个小计层。");
                SortButton(row.Cells[left - 1], false, rows[key++].Id);
                if (_settings.NumberChildren) row.Cells[left - 1].Text = $"{i - start + 1}. {row.Cells[left - 1].Text}";
                if (!_settings.ShowProgress) continue;
                for (int column = left; column < left + columns.Count; column++)
                {
                    var cell = row.Cells[column];
                    if (cell.MatrixAggregateValue is not double value || original[^1].Cells[column].MatrixAggregateValue is not double total || total == 0)
                    {
                        cell.Text = _matrix.EmptyCellText;
                        cell.NumericValue = null;
                        continue;
                    }
                    double ratio = value / total;
                    if (!double.IsFinite(ratio)) throw new ReportLayoutException("矩阵占比超出有效数值范围。");
                    cell.Text = ratio.ToString("0.##%", CultureInfo.CurrentCulture);
                    cell.NumericValue = cell.MatrixProgress = ratio;
                    cell.FormatString = "0.##%";
                    cell.HorizontalAlignment = TextHorizontalAlignment.Center;
                }
            }
            if (all)
                for (int i = start; i < end; i++) result.Add(original[i]);
            if (_matrix.ShowColumnTotals)
            {
                if (_settings.AllowRowCollapse && !_matrix.SteppedRows) Toggle(original[^1].Cells[0], "rows", all);
                else SortButton(original[^1].Cells[0], false, "");
                result.Add(original[^1]);
            }
            table.Rows = result;
            if (collapseColumns)
            {
                bool visible = preview?.Visible(_matrix, "columns", true) ?? true;
                Toggle(header[^1], "columns", visible);
                if (!visible)
                {
                    foreach (var row in table.Rows) row.Cells.RemoveRange(left, columns.Count);
                    table.MatrixColumnSizes.RemoveRange(left, columns.Count);
                    if (table.ColumnWidths.Count > 0) table.ColumnWidths.RemoveRange(left, columns.Count);
                }
            }
        }

        /// <summary>从次轴原始桶计算排名和被折叠范围的小计。仅插入次轴明细和小计，防止同一笔交易二次进入总计。</summary>
        /// <param name="table">主轴网格，还没有合并阶梯标题。</param>
        /// <param name="dimensions">行维度定义。</param>
        /// <param name="rows">与主轴完全一致的行键顺序。</param>
        private void AddSecondary(TableLayoutContent table, List<MatrixDimensionDefinition> dimensions, List<DimensionKey> rows)
        {
            var token = _options.RuntimeCancellationToken;
            var keys = _keys.Values.ToList();
            SortKeys(keys, _secondary, _buckets, _matrix.AggregateKind, false, token);
            int top = _settings.TopCount == 0 ? keys.Count : Math.Min(_settings.TopCount, keys.Count);
            bool showTop = _options.MatrixPreview?.Visible(_matrix, "top", _settings.ShowTopItems) ?? _settings.ShowTopItems;
            bool showOthers = _options.MatrixPreview?.Visible(_matrix, "other", _settings.ShowOtherItems) ?? _settings.ShowOtherItems;
            var ranks = keys.Select((key, index) => (key.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);
            var buckets = new MatrixSparseBucketIndex<AggregateBucket>(_buckets, ranks, token);
            var entries = new List<MatrixColumnEntry>();
            var titles = new List<string>();
            for (int tier = 0; tier < 2; tier++)
            {
                int begin = tier == 0 ? 0 : top, end = tier == 0 ? top : keys.Count;
                bool shown = tier == 0 ? showTop : showOthers;
                if (shown)
                    for (int i = begin; i < end; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        entries.Add(new(keys[i], keys[i], -1, i, 1));
                        titles.Add(keys[i].Labels[0]);
                    }
                // 折叠的排名分支用汇总列替代隐藏成员。展开后仍由独立的合计开关决定是否保留。
                bool collapsedTop = !showTop && _settings.AllowColumnCollapse && _settings.TopCount > 0 && _settings.ShowOtherTotal;
                bool subtotal = tier == 0 ? _settings.ShowTopTotal || collapsedTop : _settings.ShowOtherTotal && _settings.TopCount > 0;
                if (!subtotal) continue;
                string title = tier == 0 ? _matrix.TotalText : $"{_settings.OtherTitle} ({end - begin})";
                var label = new DimensionKey($"summary:{tier}", [title], [title], null, [title]);
                entries.Add(new(null, label, 0, begin, end - begin, UseDetailStyle: true));
                titles.Add(title);
            }
            if (entries.Count == 0)
            {
                // 全部子列均折叠时仅在预览中保留可恢复的空标题，不能把未勾选的排名内合计写入打印结果。
                if (!_settings.AllowColumnCollapse || _options.MatrixPreview is null || showTop) return;
                var placeholder = new DimensionKey("collapsed", [""], [""], null, [""]);
                entries.Add(new(null, placeholder, 0, 0, 0));
                titles.Add("");
            }
            var grid = BuildTable(_matrix, dimensions, _secondary, rows, entries, buckets, null);
            int left = table.HeaderColumnCount, beforeTotal = table.MatrixColumnSizes.Count - (_matrix.ShowRowTotals ? 1 : 0);
            _secondaryCount = entries.Count;
            for (int index = 0; index < grid.Rows.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var row = table.Rows[index];
                var extra = grid.Rows[index];
                if (index == 0)
                {
                    var cells = titles.Select(title =>
                    {
                        var cell = CreateCell(title);
                        ApplyBranchHeader(cell, secondary: true);
                        return cell;
                    }).ToList();
                    if (_settings.TopCount > 0 && _settings.ShowOtherTotal)
                    {
                        var other = cells[^1];
                        if (_settings.OtherHeaderPadding is { } padding)
                        {
                            other.Padding = padding.Clone();
                            if (_settings.AllowColumnCollapse && _options.MatrixPreview is not null)
                                table.MatrixOtherHeader = (other, other.Text);
                        }
                        if (_settings.AllowColumnCollapse) Toggle(other, "other", showOthers);
                    }
                    row.Cells.InsertRange(beforeTotal, cells);
                }
                else row.Cells.InsertRange(beforeTotal, extra.Cells.Skip(left).Take(entries.Count));
            }
            table.MatrixColumnSizes.InsertRange(beforeTotal, Enumerable.Repeat(_matrix.ColumnSizes?.Detail, entries.Count));
            if (table.ColumnWidths.Count != 0)
                table.ColumnWidths.InsertRange(beforeTotal, Enumerable.Repeat(MatrixColumnWidthResolver.Resolve(_matrix.ColumnSizes?.Detail,
                    table.ColumnWidths.ElementAtOrDefault(left) is > 0 and var width ? width : 25, _matrix.DataColumnMinWidth), entries.Count));
        }

        /// <summary>两层表头共用成员角色。次轴可单独覆盖底色，不改变主分组、数据行或最右侧总计。</summary>
        /// <param name="cell">本次生成的标题格。</param>
        /// <param name="secondary">是否属于独立排名轴。</param>
        private void ApplyBranchHeader(TableLayoutCell cell, bool secondary)
        {
            MatrixAppearanceResolver.Apply(cell, _matrix.Appearance?.Headers.FirstOrDefault()?.Detail);
            if (secondary && !string.IsNullOrWhiteSpace(_settings.SecondaryHeaderBackground))
                cell.Background = _settings.SecondaryHeaderBackground;
        }

        /// <summary>阶梯结构定型后补入分支标题或动态趋势行。合并标题与图形均随公共分页器处理。</summary>
        /// <param name="table">阶梯行已定型的矩阵网格。</param>
        /// <param name="columns">主轴动态列数。</param>
        internal void Finish(TableLayoutContent table, int columns)
        {
            if (_secondaryCount != 0)
            {
                var titles = table.Rows[0].Cells;
                var cells = new List<TableLayoutCell>();
                if (columns != 0)
                {
                    var primary = CreateCell(_settings.PrimaryTitle);
                    primary.ColumnSpan = columns;
                    cells.Add(primary);
                }
                var secondary = CreateCell(_settings.SecondaryTitle);
                secondary.ColumnSpan = _secondaryCount;
                if (_settings.AllowColumnCollapse)
                    Toggle(secondary, "top", _options.MatrixPreview?.Visible(_matrix, "top", _settings.ShowTopItems) ?? _settings.ShowTopItems);
                cells.Add(secondary);
                foreach (var cell in cells)
                {
                    ApplyBranchHeader(cell, ReferenceEquals(cell, secondary));
                    cell.HorizontalAlignment = TextHorizontalAlignment.Center;
                }
                // 行标题和总计原型跨两层列标题。沿用已经附着的排序命令及角色样式。
                titles[0].RowSpan = 2;
                cells.Insert(0, titles[0]);
                titles.RemoveAt(0);
                if (_matrix.ShowRowTotals)
                {
                    titles[^1].RowSpan = 2;
                    cells.Add(titles[^1]);
                    titles.RemoveAt(titles.Count - 1);
                }
                table.Rows.Insert(0, new() { Cells = cells, Height = table.Rows[0].Height, MatrixAppearance = table.Rows[0].MatrixAppearance });
                table.HeaderRowCount++;
            }
            if (!_settings.ShowTrend || table.Rows.Count < 2) return;
            var total = table.Rows[^1];
            var trend = new TableLayoutRow { Height = _settings.TrendHeight };
            var caption = total.Cells[0];
            caption.RowSpan = 2;
            trend.Cells.Add(caption);
            total.Cells.RemoveAt(0);
            for (int i = 0; i < columns; i++)
            {
                var cell = CreateCell("");
                MatrixAppearanceResolver.Apply(cell, _matrix.Appearance?.Total?.Detail);
                cell.MatrixTrend = _orderedTrends?[i];
                trend.Cells.Add(cell);
            }
            if (_matrix.ShowRowTotals)
            {
                var overall = total.Cells[^1];
                overall.RowSpan = 2;
                trend.Cells.Add(overall);
                total.Cells.RemoveAt(total.Cells.Count - 1);
            }
            trend.MatrixAppearance = new MatrixRowAppearance { Height = _settings.TrendHeight, AutoSize = false };
            table.Rows.Insert(table.Rows.Count - 1, trend);
        }

        private List<double>?[]? _orderedTrends;

        /// <summary>登记有效标题的排序操作。预览箭头只标识当前选中的排序依据。</summary>
        /// <param name="cell">标题格。</param>
        /// <param name="rows">点击列时为真。</param>
        /// <param name="member">对应成员或合计键。</param>
        private void SortButton(TableLayoutCell cell, bool rows, string member)
        {
            if (!_settings.AllowSort || _options.MatrixPreview is not { } preview) return;
            cell.PreviewTableCommand = preview.Sort(_matrix, rows, member);
            if (preview.SortChoice(_matrix, rows) is { } choice && choice.Key == member)
                cell.Text += choice.Descending ? " ↓" : " ↑";
        }

        /// <summary>给当前帧的标题附加展开入口及方向提示。非交互输出不写入按钮文字。</summary>
        /// <param name="cell">分组标题格。</param>
        /// <param name="group">分组的会话键。</param>
        /// <param name="visible">当前可见性。</param>
        private void Toggle(TableLayoutCell cell, string group, bool visible)
        {
            if (_options.MatrixPreview is not { } preview) return;
            cell.PreviewTableCommand = preview.Toggle(_matrix, group);
            cell.Text = (visible ? "▾ " : "▸ ") + cell.Text;
        }
    }
}
