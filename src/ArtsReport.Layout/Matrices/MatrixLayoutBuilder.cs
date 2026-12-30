using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 将 Matrix 多级维度和聚合定义转换为渲染层统一使用的表格布局。
/// </summary>
internal static partial class MatrixLayoutBuilder
{
    /// <summary>
    /// 创建交叉表布局；数据源或维度不完整时返回带中文诊断信息的单行表格。
    /// </summary>
    public static TableLayoutContent Create(MatrixObject matrix, ReportLayoutOptions options)
    {
        CancellationToken cancellationToken = options.RuntimeCancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        if (!double.IsFinite(matrix.RowHeaderMinWidth) || matrix.RowHeaderMinWidth < 0
            || !double.IsFinite(matrix.DataColumnMinWidth) || matrix.DataColumnMinWidth < 0)
            throw new ReportLayoutException($"Matrix {matrix.Name} 的最小列宽必须是非负有限毫米数值。");
        ReportDataTable? table = ResolveTable(matrix, options);
        if (table is null)
        {
            return CreateDiagnostic("Matrix 未找到可用数据源。");
        }

        List<MatrixDimensionDefinition> rowDimensions = GetDimensions(matrix.RowDimensions, matrix.RowExpression, matrix.CornerText);
        List<MatrixDimensionDefinition> columnDimensions = GetDimensions(matrix.ColumnDimensions, matrix.ColumnExpression, string.Empty);
        if (rowDimensions.Count == 0 || columnDimensions.Count == 0)
        {
            return CreateDiagnostic("Matrix 必须设置至少一个行维度和一个列维度。");
        }

        // 仅启用定位时预计算模板路径；空项过滤不改变源集合的物理下标，不在逐记录循环中扫描模板。
        string[]? rowProperties = options.MatrixExpressionFailure is null ? null
            : GetDimensionProperties(matrix.RowDimensions, matrix.RowExpression, nameof(matrix.RowDimensions), nameof(matrix.RowExpression));
        string[]? columnProperties = options.MatrixExpressionFailure is null ? null
            : GetDimensionProperties(matrix.ColumnDimensions, matrix.ColumnExpression, nameof(matrix.ColumnDimensions), nameof(matrix.ColumnExpression));

        List<DimensionKey> rowKeys = [];
        List<DimensionKey> columnKeys = [];
        HashSet<string> rowIds = new(StringComparer.Ordinal);
        HashSet<string> columnIds = new(StringComparer.Ordinal);
        var measures = GetRowMeasures(matrix);
        ValidateMatrixIndicators(matrix.Indicators);
        var advanced = matrix.Advanced is { } configuration ? new AdvancedMatrixData(matrix, configuration, options) : null;
        var indexes = measures.Select(_ => new Dictionary<(string Row, string Column), AggregateBucket>()).ToArray();
        ReportDataRow? previousRow = options.ExecutionContext.CurrentRow;
        string? previousDataSourceName = options.ExecutionContext.CurrentDataSourceName;
        var previousFooter = options.ExecutionContext.FooterRows;
        try
        {
            // 交叉表可能嵌在另一数据源的Band中，关联字段必须从实际Matrix表出发导航。
            options.ExecutionContext.CurrentDataSourceName = table.Name;
            // 固定尾带内的交叉表仍遍历自己的数据，不把各行的限定字段都替换为本页末行。
            options.ExecutionContext.FooterRows = null;
            foreach (ReportDataRow row in table.Rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                options.ExecutionContext.CurrentRow = row;
                if (!MatchesFilter(matrix, options)) continue;
                DimensionKey rowKey = EvaluateKey(rowDimensions, matrix, options, rowProperties);
                DimensionKey columnKey = EvaluateKey(columnDimensions, matrix, options, columnProperties);
                if (rowIds.Add(rowKey.Id)) rowKeys.Add(rowKey);
                if (columnIds.Add(columnKey.Id)) columnKeys.Add(columnKey);

                (string Row, string Column) key = (rowKey.Id, columnKey.Id);
                // 一条记录只计算一次过滤和行列键。每个指标单独聚合，平均值合并时继续使用真实记录数。
                for (int index = 0; index < measures.Length; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var buckets = indexes[index];
                    if (!buckets.TryGetValue(key, out var bucket)) buckets[key] = bucket = new AggregateBucket();
                    var measure = measures[index];
                    var (value, amount) = EvaluateValue(matrix, options, measure, index);
                    bucket.Add(value, measure?.AggregateKind ?? matrix.AggregateKind, amount);
                    if (index == 0) advanced?.Observe(rowKey, columnKey, value);
                }
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            options.ExecutionContext.CurrentRow = previousRow;
            options.ExecutionContext.CurrentDataSourceName = previousDataSourceName;
            options.ExecutionContext.FooterRows = previousFooter;
        }

        var primary = measures[0]?.AggregateKind ?? matrix.AggregateKind;
        if (advanced?.Sort(rowKeys, rowDimensions, indexes[0], true) != true)
            SortKeys(rowKeys, rowDimensions, indexes[0], primary, true, cancellationToken);
        if (advanced?.Sort(columnKeys, columnDimensions, indexes[0], false) != true)
            SortKeys(columnKeys, columnDimensions, indexes[0], primary, false, cancellationToken);
        Dictionary<string, int> columnRanks = columnKeys.Select((key, index) => (key.Id, index)).ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        var tables = new TableLayoutContent[measures.Length];
        var columnEntries = CreateColumnEntries(matrix, columnDimensions, columnKeys, cancellationToken);
        var paths = columnEntries.Select(entry => entry.IsSubtotal
            ? entry.PrefixKey.SortValues[..(entry.SubtotalLevel + 1)] : entry.PrefixKey.SortValues).ToArray();
        for (int index = 0; index < measures.Length; index++)
        {
            var buckets = new MatrixSparseBucketIndex<AggregateBucket>(indexes[index], columnRanks, cancellationToken);
            tables[index] = BuildTable(matrix, rowDimensions, columnDimensions, rowKeys, columnEntries, buckets, measures[index]);
            MatrixHighlightResolver.Apply(tables[index], matrix, table.Name, options, paths);
        }
        var result = tables[0];
        ApplyHeaderPictures(result, matrix, rowKeys, columnKeys, options, table.Name);
        ApplyDetailLinks(result, matrix, rowKeys, columnKeys, cancellationToken);
        if (matrix.UseNativeCorner) MatrixCornerLayoutBuilder.Apply(result, matrix, options);
        if (matrix.UseNativeColumnHeaders || matrix.UseNativeCorner) MatrixColumnHeaderMerger.Apply(result, options.RuntimeCancellationToken);
        if (matrix.ColumnComparisons.Count > 0) AppendComparisonColumns(result, matrix, columnKeys, cancellationToken);
        advanced?.Apply(result, rowDimensions, rowKeys, columnKeys);
        if (matrix.SteppedRows) ArrangeSteppedRows(result, matrix, cancellationToken);
        else
        {
            MatrixTotalHeaderMerger.Apply(result, matrix, options.RuntimeCancellationToken);
            if (matrix.UseNativeRowHeaders) MatrixNativeSubtotalHeaderMerger.Apply(result, options.RuntimeCancellationToken);
            if (matrix.MergeRowHeaders) MatrixRowHeaderMerger.Apply(result, options.RuntimeCancellationToken);
        }
        if (measures[0] is not null)
        {
            if (matrix.MeasuresSideBySide) InterleaveColumns(tables, matrix, cancellationToken);
            else InterleaveMeasures(tables, measures, matrix, cancellationToken);
        }
        advanced?.Finish(result, columnKeys.Count);
        if (!string.IsNullOrWhiteSpace(matrix.Title)) AddMatrixTitle(result, matrix);
        if (matrix.HideRowHeaders) MatrixPlacement.HideHeaders(result, cancellationToken);
        if (!matrix.AutoSize && !result.MatrixColumnSizes.Any(size => size?.AutoSize == true)
            && !result.Rows.Any(row => row.MatrixAppearance?.AutoSize == true))
            MatrixGlassFill.Apply(result, Math.Max(matrix.Width, result.ColumnWidths.Sum()), options.RuntimeCancellationToken);
        return result;
    }

    /// <summary>按已排序的共同维度物化一个指标的矩阵，包括明细、小计、总计及交叉汇总。</summary>
    /// <param name="matrix">只读矩阵定义。</param>
    /// <param name="rowDimensions">生效的行维度。</param>
    /// <param name="columnDimensions">生效的列维度。</param>
    /// <param name="rowKeys">按分组路径排序后的行键。</param>
    /// <param name="columnEntries">所有指标共用的排序后列键和小计位置。</param>
    /// <param name="buckets">本指标已经过滤并聚合的稀疏索引，携带本次取消令牌。</param>
    /// <param name="measure">独立行指标，空值表示原有单指标配置。</param>
    /// <returns>尚未压缩重复表头的逻辑表格。</returns>
    private static TableLayoutContent BuildTable(
        MatrixObject matrix,
        IReadOnlyList<MatrixDimensionDefinition> rowDimensions,
        IReadOnlyList<MatrixDimensionDefinition> columnDimensions,
        IReadOnlyList<DimensionKey> rowKeys,
        IReadOnlyList<MatrixColumnEntry> columnEntries,
        MatrixSparseBucketIndex<AggregateBucket> buckets, MatrixMeasureDefinition? measure)
    {
        TableLayoutContent content = new() { IsMatrix = true, RepeatHeader = true, HeaderRowCount = columnDimensions.Count,
            HeaderColumnCount = rowDimensions.Count, HorizontalPagination = matrix.HorizontalPagination };
        ApplyMinimumColumnWidths(content, matrix, rowDimensions.Count, columnEntries.Count + (matrix.ShowRowTotals ? 1 : 0));
        MatrixColumnWidthResolver.Apply(content, matrix, rowDimensions.Count, columnEntries.Select(entry => entry.SubtotalLevel).ToArray());
        for (int level = 0; level < columnDimensions.Count; level++)
        {
            buckets.CancellationToken.ThrowIfCancellationRequested();
            List<TableLayoutCell> headerCells = [];
            for (int rowLevel = 0; rowLevel < rowDimensions.Count; rowLevel++)
            {
                string title = level == columnDimensions.Count - 1
                    ? GetDimensionTitle(rowDimensions[rowLevel], rowLevel == 0 ? matrix.CornerText : string.Empty)
                    : string.Empty;
                headerCells.Add(CreateCell(title));
            }

            headerCells.AddRange(matrix.UseNativeColumnHeaders
                ? CreateNativeColumnHeaderCells(columnEntries, (level, columnDimensions.Count), matrix, buckets.CancellationToken)
                : CreateColumnHeaderCells(columnEntries, level, matrix.ColumnSubtotalText, buckets.CancellationToken));
            if (matrix.ShowRowTotals)
            {
                var total = CreateCell(matrix.UseNativeColumnHeaders
                    ? level == 0 ? NativeColumnTotalLabel(matrix.Appearance?.Headers.FirstOrDefault()?.Total, matrix.TotalText) : string.Empty
                    : level == columnDimensions.Count - 1 ? matrix.TotalText : string.Empty);
                if (matrix.UseNativeColumnHeaders && level == 0) total.RowSpan = columnDimensions.Count;
                headerCells.Add(total);
            }

            var appearance = matrix.Appearance?.Headers.ElementAtOrDefault(level);
            var header = MatrixAppearanceResolver.CreateRow(headerCells, appearance, 0);
            MatrixAppearanceResolver.ApplyHeader(header, appearance, rowDimensions.Count, columnEntries.Select(entry => entry.SubtotalLevel).ToArray());
            content.Rows.Add(header);
        }

        int[] rowGroupStarts = new int[Math.Max(0, rowDimensions.Count - 1)];
        for (int rowIndex = 0; rowIndex < rowKeys.Count; rowIndex++)
        {
            buckets.CancellationToken.ThrowIfCancellationRequested();
            DimensionKey rowKey = rowKeys[rowIndex];
            List<TableLayoutCell> cells = rowKey.Labels.Select(CreateCell).ToList();
            var appearance = measure?.Appearance?.Detail ?? matrix.Appearance?.Detail;
            cells.AddRange(columnEntries.Select(entry => CreateAggregateCell(matrix, measure, GetBuckets(buckets, rowKey, entry), entry.IsSubtotal, MatrixAppearanceResolver.Column(appearance, entry.StyleLevel))));
            if (matrix.ShowRowTotals)
            {
                cells.Add(CreateAggregateCell(matrix, measure, buckets.GetRange(rowKey.Id, 0, buckets.ColumnCount), true, appearance?.Total));
            }
            var detailRow = MatrixAppearanceResolver.CreateRow(cells, appearance, 0);
            for (int index = 0; index < rowDimensions.Count; index++)
                MatrixAppearanceResolver.Apply(cells[index], matrix.Appearance?.Detail.RowHeaders.ElementAtOrDefault(index));
            detailRow.MatrixRowHeaderPath = rowKey.Values;
            detailRow.MatrixDimensionValues = rowKey.SortValues;
            content.Rows.Add(detailRow);

            if (matrix.ShowSubtotals && rowDimensions.Count > 1)
            {
                foreach (AxisGroupRange group in CloseAxisGroups(rowKeys, rowIndex, rowGroupStarts))
                {
                    IEnumerable<DimensionKey> subtotalRows = EnumerateAxisRange(rowKeys, group.Start, group.Count);
                    content.Rows.Add(CreateSubtotalRow(matrix, rowDimensions.Count, group.Level, rowKey, subtotalRows, columnEntries, buckets, measure));
                }
            }
        }

        if (matrix.ShowColumnTotals)
        {
            List<TableLayoutCell> cells = [CreateCell(matrix.TotalText)];
            for (int index = 1; index < rowDimensions.Count; index++)
            {
                cells.Add(CreateCell(string.Empty));
            }

            var appearance = measure?.Appearance?.Total ?? matrix.Appearance?.Total;
            cells.AddRange(columnEntries.Select(entry => CreateAggregateCell(matrix, measure, GetBuckets(buckets, rowKeys, entry), true, MatrixAppearanceResolver.Column(appearance, entry.StyleLevel))));
            if (matrix.ShowRowTotals)
            {
                cells.Add(CreateAggregateCell(matrix, measure, buckets.Values, true, appearance?.Total));
            }

            var bottom = MatrixAppearanceResolver.CreateRow(cells, appearance, 0);
            for (int index = 0; index < rowDimensions.Count; index++)
                MatrixAppearanceResolver.Apply(cells[index], matrix.Appearance?.Total?.RowHeaders.ElementAtOrDefault(index));
            content.Rows.Add(bottom);
        }

        return content;
    }

    /// <summary>保留设计宽度均分作为下限，再按标题/数值列最小毫米宽扩展；所有输出端消费同一列权重与总宽。</summary>
    private static void ApplyMinimumColumnWidths(TableLayoutContent content, MatrixObject matrix, int headerColumns, int dataColumns)
    {
        if (matrix.RowHeaderMinWidth == 0 && matrix.DataColumnMinWidth == 0) return;
        int count = headerColumns + dataColumns;
        double fallback = double.IsFinite(matrix.Width) && matrix.Width > 0 ? matrix.Width / count : 1;
        content.ColumnWidths = Enumerable.Repeat(Math.Max(fallback, matrix.RowHeaderMinWidth), headerColumns)
            .Concat(Enumerable.Repeat(Math.Max(fallback, matrix.DataColumnMinWidth), dataColumns)).ToList();
        if (!double.IsFinite(content.ColumnWidths.Sum()))
            throw new ReportLayoutException($"Matrix {matrix.Name} 的动态列宽总和超出有限数值范围。");
    }

    /// <summary>
    /// 合并同一父级路径下连续且相同的列标题，生成渲染器和 XLSX 共用的 ColumnSpan。
    /// </summary>
    private static IEnumerable<TableLayoutCell> CreateColumnHeaderCells(IReadOnlyList<MatrixColumnEntry> entries, int level, string subtotalText, CancellationToken cancellationToken)
    {
        int index = 0;
        while (index < entries.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MatrixColumnEntry entry = entries[index];
            if (entry.IsSubtotal)
            {
                yield return CreateCell(entry.SubtotalLevel == level ? $"{entry.PrefixKey.Values[level]} {subtotalText}" : string.Empty);
                index++;
                continue;
            }
            DimensionKey current = entry.DetailKey!;
            int span = 1;
            while (index + span < entries.Count && !entries[index + span].IsSubtotal
                && HasSamePrefix(current, entries[index + span].DetailKey!, level + 1)) span++;
            TableLayoutCell cell = CreateCell(current.Labels[level]);
            cell.ColumnSpan = span;
            yield return cell;
            index += span;
        }
    }

    /// <summary>在当前父路径闭合时按原始桶合并小计，避免将展示文字或已舍入均值再次聚合。</summary>
    /// <param name="matrix">矩阵分组和外观定义。</param>
    /// <param name="rowDimensionCount">行标题列数。</param>
    /// <param name="level">从零起算的父分组层级。</param>
    /// <param name="key">当前组最后一行的维度路径。</param>
    /// <param name="subtotalRows">属于此小计的全部明细行键。</param>
    /// <param name="columnEntries">按显示次序排列的明细列和小计列。</param>
    /// <param name="buckets">当前指标的稀疏交叉桶索引。</param>
    /// <param name="measure">多行模式下的当前指标，单指标模式为空。</param>
    /// <returns>具有对应级别标题和格式的小计行。</returns>
    private static TableLayoutRow CreateSubtotalRow(MatrixObject matrix, int rowDimensionCount, int level, DimensionKey key,
        IEnumerable<DimensionKey> subtotalRows, IReadOnlyList<MatrixColumnEntry> columnEntries,
        MatrixSparseBucketIndex<AggregateBucket> buckets, MatrixMeasureDefinition? measure)
    {
        List<TableLayoutCell> cells = [];
        var appearance = matrix.Appearance?.Subtotals.ElementAtOrDefault(level);
        for (int index = 0; index < rowDimensionCount; index++)
        {
            string text = matrix.UseNativeRowHeaders
                ? index <= level ? key.Values[index] : index == level + 1 ? NativeSubtotalLabel(appearance, index, matrix.SubtotalText) : string.Empty
                : index == level ? $"{key.Values[level]} {matrix.SubtotalText}" : string.Empty;
            cells.Add(CreateCell(text));
        }
        cells.AddRange(columnEntries.Select(entry => CreateAggregateCell(matrix, measure, GetBuckets(buckets, subtotalRows, entry), true, MatrixAppearanceResolver.Column(appearance, entry.StyleLevel))));
        if (matrix.ShowRowTotals) cells.Add(CreateAggregateCell(matrix, measure, buckets.GetRows(subtotalRows.Select(row => row.Id), 0, buckets.ColumnCount), true, appearance?.Total));
        var row = MatrixAppearanceResolver.CreateRow(cells, appearance, rowDimensionCount);
        row.MatrixDimensionValues = key.SortValues[..(level + 1)];
        if (matrix.UseNativeRowHeaders)
        {
            row.MatrixRowHeaderPath = key.Values.Take(level + 1).ToArray();
            row.MatrixSubtotalLevel = level;
        }
        return row;
    }

    /// <summary>原生汇总只消费明确静态标签，字段占位及表达式不能被当作动态业务数据。</summary>
    private static string NativeSubtotalLabel(MatrixRowAppearance? appearance, int index, string fallback)
    {
        var cell = appearance?.RowHeaders.ElementAtOrDefault(index);
        return cell is not null && string.IsNullOrEmpty(cell.Expression) && !string.IsNullOrWhiteSpace(cell.Text) ? cell.Text : fallback;
    }

    private static bool HasSamePrefix(DimensionKey left, DimensionKey right, int length)
    {
        // 分组身份必须与聚合键保持Ordinal；文化排序可能忽略控制字符，不能据此合并业务维度。
        for (int index = 0; index < length; index++) if (!string.Equals(left.Values[index], right.Values[index], StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>层级排序保证父路径连续；各层只维护起点，在相邻键变化时从内到外关闭，不再扫描全轴。</summary>
    private static IEnumerable<AxisGroupRange> CloseAxisGroups(IReadOnlyList<DimensionKey> keys, int index, int[] starts)
    {
        DimensionKey current = keys[index];
        DimensionKey? next = index + 1 < keys.Count ? keys[index + 1] : null;
        for (int level = starts.Length - 1; level >= 0; level--)
        {
            if (next is not null && HasSamePrefix(current, next, level + 1)) continue;
            AxisGroupRange group = new(level, starts[level], index - starts[level] + 1);
            starts[level] = index + 1;
            yield return group;
        }
    }

    /// <summary>按索引惰性枚举确定范围，支持重复聚合；不能用Skip扫描前面的无关父组，也不复制全组数组。</summary>
    private static IEnumerable<DimensionKey> EnumerateAxisRange(IReadOnlyList<DimensionKey> keys, int start, int count)
    {
        for (int index = start; index < start + count; index++) yield return keys[index];
    }

    /// <summary>描述已排序轴上闭合父组的层级与连续范围。</summary>
    private readonly record struct AxisGroupRange(int Level, int Start, int Count);

    /// <summary>在每个多级列父组末尾插入小计列；总计继续只聚合明细列，避免重复计数。</summary>
    private static IReadOnlyList<MatrixColumnEntry> CreateColumnEntries(MatrixObject matrix, IReadOnlyList<MatrixDimensionDefinition> dimensions, IReadOnlyList<DimensionKey> columnKeys, CancellationToken cancellationToken)
    {
        List<MatrixColumnEntry> entries = [];
        int[] groupStarts = new int[Math.Max(0, dimensions.Count - 1)];
        for (int index = 0; index < columnKeys.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DimensionKey key = columnKeys[index];
            entries.Add(new MatrixColumnEntry(key, key, -1, index, 1));
            if (!matrix.ShowColumnSubtotals || dimensions.Count < 2) continue;
            foreach (AxisGroupRange group in CloseAxisGroups(columnKeys, index, groupStarts))
            {
                entries.Add(new MatrixColumnEntry(null, key, group.Level, group.Start, group.Count));
            }
        }
        return entries;
    }

    /// <summary>明细单格保留字典查找，列小计使用连续范围稀疏索引。</summary>
    private static IEnumerable<AggregateBucket> GetBuckets(MatrixSparseBucketIndex<AggregateBucket> buckets, DimensionKey rowKey, MatrixColumnEntry entry)
    {
        return entry.IsSubtotal ? buckets.GetRange(rowKey.Id, entry.ColumnStart, entry.ColumnCount) : buckets.GetCell(rowKey.Id, entry.DetailKey!.Id);
    }

    /// <summary>行小计和列总计复用相同稀疏范围入口，保持旧行优先/列次序。</summary>
    private static IEnumerable<AggregateBucket> GetBuckets(MatrixSparseBucketIndex<AggregateBucket> buckets, IEnumerable<DimensionKey> rowKeys, MatrixColumnEntry entry)
    {
        return buckets.GetRows(rowKeys.Select(row => row.Id), entry.ColumnStart, entry.ColumnCount);
    }

    /// <summary>合并聚合桶、格式化数值并按声明顺序应用 Matrix 条件样式。</summary>
    /// <param name="matrix">包含缺省格式、空值文本和条件样式的模板。</param>
    /// <param name="measure">当前行指标，存在独立数字格式时优先采用。</param>
    /// <param name="buckets">落在本单元格交叉范围内的实际聚合结果。</param>
    /// <param name="isTotal">是否在小计或总计位置应用样式。</param>
    /// <param name="appearance">对应模板角色的静态外观。</param>
    /// <returns>用于预览和结构化导出的格式化数值格。</returns>
    private static TableLayoutCell CreateAggregateCell(MatrixObject matrix, MatrixMeasureDefinition? measure, IEnumerable<AggregateBucket> buckets, bool isTotal, TableCell? appearance = null)
    {
        AggregateBucket merged = new();
        var aggregate = measure?.AggregateKind ?? matrix.AggregateKind;
        foreach (AggregateBucket bucket in buckets) merged.Merge(bucket, aggregate);
        double? value = merged.GetValue(aggregate);
        var numberFormat = measure?.NumberFormat ?? appearance?.NumberFormat;
        var valueFormat = measure?.NumberFormat is null ? appearance?.ValueFormat : null;
        ReportValueFormatResolver.Validate(numberFormat, valueFormat);
        // 货币显示必须消费原生十进制合计。将半分金额先转成二进制浮点会使金额少一分。
        // 排序、条件样式、XLSX 原始数值仍使用统一的数值接口。
        object? display = aggregate == MatrixAggregateKind.Sum && numberFormat?.Currency == true &&
            merged.DecimalSum is decimal amount ? (object)amount : value;
        TableLayoutCell cell = CreateCell(value is double number ?
            measure?.NumberFormat is not null || string.IsNullOrWhiteSpace(matrix.ValueFormat) && (numberFormat is not null || valueFormat is not null)
                ? ReportValueFormatResolver.Format(display, numberFormat, valueFormat) : FormatAggregateValue(number, matrix) : matrix.EmptyCellText);
        cell.MatrixAggregateValue = value;
        if (!isTotal && matrix.Indicators.Count != 0) AddMatrixIndicators(cell, matrix.Indicators);
        string? excelFormat = measure?.NumberFormat is { } metric ? ReportNumberFormatResolver.ExcelFormat(metric)
            : !string.IsNullOrWhiteSpace(matrix.ExcelNumberFormat) ? matrix.ExcelNumberFormat
            : !string.IsNullOrWhiteSpace(appearance?.FormatString) ? appearance.FormatString
            : string.IsNullOrWhiteSpace(matrix.ValueFormat) && appearance?.NumberFormat is ReportNumberFormat native ? ReportNumberFormatResolver.ExcelFormat(native) : null;
        cell.PreserveText = string.IsNullOrWhiteSpace(excelFormat) && (!string.IsNullOrWhiteSpace(matrix.ValueFormat) || numberFormat is not null || valueFormat is not null);
        if (value is not null && !string.IsNullOrWhiteSpace(excelFormat))
        {
            cell.NumericValue = value;
            cell.FormatString = excelFormat;
        }
        MatrixAppearanceResolver.Apply(cell, appearance);
        foreach (MatrixCellStyleRule rule in matrix.CellStyleRules.Where(rule => rule.Matches(value, isTotal)))
        {
            if (!string.IsNullOrWhiteSpace(rule.Foreground)) cell.Foreground = rule.Foreground;
            if (!string.IsNullOrWhiteSpace(rule.Background)) cell.Background = rule.Background;
            if (rule.FontSize is > 0) cell.FontSize = rule.FontSize;
            if (rule.Bold is not null) cell.Bold = rule.Bold;
            if (rule.Italic is not null) cell.Italic = rule.Italic;
        }
        return cell;
    }

    /// <summary>显式格式仅改变显示文字；默认保留两位小数，极限值舍入越界时改用可往返格式，无效格式给出中文诊断。</summary>
    private static string FormatAggregateValue(double value, MatrixObject matrix)
    {
        if (!double.IsFinite(value)) throw new ReportLayoutException("Matrix 聚合结果必须是有限数值。");
        if (!string.IsNullOrWhiteSpace(matrix.ValueFormat))
        {
            try { return value.ToString(matrix.ValueFormat, CultureInfo.CurrentCulture); }
            catch (FormatException)
            {
                throw new ReportLayoutException($"Matrix {matrix.Name} 的数值显示格式无效。");
            }
        }
        string text = value.ToString("0.##", CultureInfo.CurrentCulture);
        return double.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out double parsed) && double.IsFinite(parsed)
            ? text : value.ToString("R", CultureInfo.CurrentCulture);
    }
    private static DimensionKey EvaluateKey(
        IReadOnlyList<MatrixDimensionDefinition> dimensions,
        MatrixObject matrix,
        ReportLayoutOptions options,
        IReadOnlyList<string>? properties)
    {
        object?[] sortValues = dimensions.Select((dimension, index) =>
        {
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            object? value = EvaluateObservedExpression(matrix, options, dimension.Expression, properties?[index] ?? string.Empty);
            // 同步宿主回调无法被强制打断，返回后必须立即复核，不能继续求值下一维度。
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            return value;
        }).ToArray();
        string[] values = sortValues.Select(value =>
        {
            string text = Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
            return string.IsNullOrEmpty(text) ? matrix.NullDimensionText : text;
        }).ToArray();
        // 空维度沿用占位文字的排序规则，避免升级后已有报表的“未分类”位置变化。
        for (int index = 0; index < sortValues.Length; index++)
        {
            if (sortValues[index] is null or DBNull || sortValues[index] is string { Length: 0 })
                sortValues[index] = values[index];
        }
        // 每段写UTF-16长度和内容，维度值可含任意分隔字符；转义后再拼分隔符仍会在段边界碰撞。
        string id = string.Concat(values.Select(value => value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value));
        // 标题替换不影响原始分组身份。相同标题仍允许代表不同的内部编号。
        var labels = values;
        for (int index = 0; index < dimensions.Count; index++)
        {
            var names = dimensions[index].DisplayLabels;
            if (names.Count == 0 || !int.TryParse(values[index], out int key) || key < 1 || key > names.Count) continue;
            if (ReferenceEquals(labels, values)) labels = (string[])values.Clone();
            labels[index] = names[key - 1];
        }
        return new DimensionKey(id, values, sortValues, options.ExecutionContext.CurrentRow, labels);
    }

    /// <summary>求取当前记录的单个指标，计数直接返回一，其他指标仅接受可转换为有限数值的输入。</summary>
    /// <param name="matrix">持有源表达式的原始矩阵。</param>
    /// <param name="options">本次执行上下文和表达式求值器。</param>
    /// <param name="measure">当前行指标，单指标为空。</param>
    /// <param name="index">在行指标集合中的零基位置，仅用于诊断。</param>
    /// <returns>当前数值及可无损求和的十进制原值。非数值时两者均为空。</returns>
    /// <exception cref="ReportLayoutException">表达式返回非有限数值。</exception>
    private static (double? Number, decimal? Amount) EvaluateValue(MatrixObject matrix, ReportLayoutOptions options, MatrixMeasureDefinition? measure, int index)
    {
        if ((measure?.AggregateKind ?? matrix.AggregateKind) == MatrixAggregateKind.Count)
        {
            return (1, null);
        }

        string? expression = measure is null ? matrix.ValueExpression : measure.ValueExpression;
        if (string.IsNullOrWhiteSpace(expression))
        {
            return default;
        }

        object? rawValue = EvaluateObservedExpression(matrix, options, expression,
            measure is null ? nameof(matrix.ValueExpression) : $"RowMeasures/{index + 1}/ValueExpression");
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        if (!TryConvertToDouble(rawValue, out double value)) return default;
        if (!double.IsFinite(value)) throw new ReportLayoutException($"Matrix {matrix.Name} 的聚合输入必须是有限数值。");
        return (value, rawValue is decimal or int or long or short or byte or uint or ulong or ushort or sbyte
            ? Convert.ToDecimal(rawValue, CultureInfo.InvariantCulture) : null);
    }

    /// <summary>过滤先于维度求值和桶创建；只接受明确bool，不把求值失败或非布尔值当作包含全部数据。</summary>
    private static bool MatchesFilter(MatrixObject matrix, ReportLayoutOptions options)
    {
        if (string.IsNullOrWhiteSpace(matrix.FilterExpression)) return true;
        if (options.EvaluateExpression is null)
            throw new ReportLayoutException($"Matrix {matrix.Name} 的过滤表达式需要配置表达式求值函数。");
        object? value = EvaluateObservedExpression(matrix, options, matrix.FilterExpression, nameof(matrix.FilterExpression));
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        return value is bool matches ? matches
            : throw new ReportLayoutException($"Matrix {matrix.Name} 的过滤表达式必须返回布尔值。");
    }

    private static List<MatrixDimensionDefinition> GetDimensions(
        IReadOnlyCollection<MatrixDimensionDefinition> dimensions,
        string? legacyExpression,
        string legacyTitle)
    {
        List<MatrixDimensionDefinition> result = dimensions
            .Where(ReportMatrixExpressionReferences.IsActiveDimension)
            .ToList();
        if (result.Count == 0 && !string.IsNullOrWhiteSpace(legacyExpression))
        {
            result.Add(new MatrixDimensionDefinition { Expression = legacyExpression, Title = legacyTitle });
        }

        return result;
    }

    /// <summary>只生成属性位置、不记录表达式和值；重复引用同一个维度对象也保留各自物理出现下标。</summary>
    private static string[] GetDimensionProperties(IReadOnlyList<MatrixDimensionDefinition> dimensions, string? legacyExpression, string collection, string legacy) =>
        ReportMatrixExpressionReferences.DimensionExpressions(dimensions, legacyExpression, collection, legacy).Select(item => item.Property).ToArray();

    /// <summary>包围原单次求值，不包装异常、不改变空求值器的原文政策，亦不把取消当作表达式错误。</summary>
    private static object? EvaluateObservedExpression(MatrixObject matrix, ReportLayoutOptions options, string expression, string property)
    {
        try { return options.EvaluateExpression is null ? expression : options.EvaluateExpression(expression, options.ExecutionContext); }
        catch (Exception error) when (options.MatrixExpressionFailure is not null && ReportComponentLayoutFactory.CanObserveFailure(error))
        {
            options.MatrixExpressionFailure(matrix, property, error);
            throw;
        }
    }

    /// <summary>按层排序有效键。仅启用合计排序时构建该轴的主指标合计索引。</summary>
    /// <param name="keys">需要原地更新顺序的唯一维度键。</param>
    /// <param name="dimensions">各层排序设置。</param>
    /// <param name="buckets">主指标全部交叉桶。</param>
    /// <param name="kind">主指标聚合方式。</param>
    /// <param name="byRow">是否按行轴构建分组索引。</param>
    /// <param name="cancellationToken">排序和合并期间检查的取消令牌。</param>
    private static void SortKeys(List<DimensionKey> keys, IReadOnlyList<MatrixDimensionDefinition> dimensions,
        Dictionary<(string Row, string Column), AggregateBucket> buckets, MatrixAggregateKind kind, bool byRow, CancellationToken cancellationToken)
    {
        // 层级不能由全局平面排序打散；None表示同一父组内按首次出现顺序，而非忽略父级。
        var totals = dimensions.Any(item => item.SortByTotal && item.SortDirection != ReportSortDirection.None)
            ? GroupTotals(buckets, kind, byRow, cancellationToken) : null;
        DimensionKey[] ordered = OrderDimensionLevel(keys, dimensions, 0, totals, cancellationToken).ToArray();
        keys.Clear();
        keys.AddRange(ordered);
    }

    /// <summary>按Ordinal身份分组，再对同父组的兄弟排序；稳定排序保留相等值的首次出现顺序。</summary>
    /// <param name="keys">当前父组包含的明细键。</param>
    /// <param name="dimensions">整条轴的排序设置。</param>
    /// <param name="level">当前分组的零基层级。</param>
    /// <param name="totals">按主指标取得兄弟组合计的委托，未启用时为空。</param>
    /// <param name="cancellationToken">递归和枚举行键时的取消令牌。</param>
    /// <returns>当前层下按路径连续展开的明细键。</returns>
    private static IEnumerable<DimensionKey> OrderDimensionLevel(IEnumerable<DimensionKey> keys,
        IReadOnlyList<MatrixDimensionDefinition> dimensions, int level, Func<IEnumerable<DimensionKey>, double?>? totals, CancellationToken cancellationToken)
    {
        if (level == dimensions.Count)
        {
            foreach (DimensionKey key in keys) { cancellationToken.ThrowIfCancellationRequested(); yield return key; }
            yield break;
        }

        IEnumerable<IGrouping<string, DimensionKey>> groups = keys.GroupBy(key => { cancellationToken.ThrowIfCancellationRequested(); return key.Values[level]; }, StringComparer.Ordinal);
        ReportSortDirection direction = dimensions[level].SortDirection;
        Func<IGrouping<string, DimensionKey>, object?> keySelector = dimensions[level].SortByTotal && totals is not null
            ? group => totals(group) : group => group.First().SortValues[level];
        if (direction == ReportSortDirection.Ascending)
            groups = groups.OrderBy(keySelector, ReportValueComparer.Dimensions);
        else if (direction == ReportSortDirection.Descending)
            groups = groups.OrderByDescending(keySelector, ReportValueComparer.Dimensions);
        foreach (IGrouping<string, DimensionKey> group in groups)
            foreach (DimensionKey key in OrderDimensionLevel(group, dimensions, level + 1, totals, cancellationToken)) yield return key;
    }

    private static ReportDataTable? ResolveTable(MatrixObject matrix, ReportLayoutOptions options)
    {
        if (!string.IsNullOrWhiteSpace(matrix.DataSourceName))
        {
            // 明确绑定找不到时不能悄悄汇总第一表，错误数据比诊断占位更危险。
            return options.ExecutionContext.TryGetTable(matrix.DataSourceName, out ReportDataTable? table) ? table : null;
        }

        return options.ExecutionContext.Tables.FirstOrDefault();
    }

    private static string GetDimensionTitle(MatrixDimensionDefinition dimension, string fallback)
    {
        return string.IsNullOrWhiteSpace(dimension.Title)
            ? (string.IsNullOrWhiteSpace(fallback) ? dimension.Expression : fallback)
            : dimension.Title;
    }

    private static TableLayoutCell CreateCell(string text)
    {
        return new TableLayoutCell { Text = text, ColumnSpan = 1, RowSpan = 1 };
    }

    private static TableLayoutContent CreateDiagnostic(string message)
    {
        return new TableLayoutContent
        {
            Rows = [new TableLayoutRow { Height = 8, Cells = [CreateCell(message)] }],
        };
    }

    private static bool TryConvertToDouble(object? value, out double result)
    {
        return double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out result)
            || double.TryParse(Convert.ToString(value, CultureInfo.CurrentCulture), NumberStyles.Any, CultureInfo.CurrentCulture, out result);
    }

    private sealed record DimensionKey(string Id, string[] Values, object?[] SortValues, ReportDataRow? FirstRow, string[] Labels);

    /// <summary>描述一个 Matrix 明细列或按父级路径聚合的列小计。</summary>
    private sealed record MatrixColumnEntry(DimensionKey? DetailKey, DimensionKey PrefixKey, int SubtotalLevel, int ColumnStart, int ColumnCount, bool UseDetailStyle = false)
    {
        /// <summary>获取当前列是否对连续分组范围做二次合并。</summary>
        public bool IsSubtotal => SubtotalLevel >= 0;

        /// <summary>获取取值样式对应的层级。独立排名范围共用动态值列的格式，它不占用主维度的小计角色。</summary>
        public int StyleLevel => UseDetailStyle ? -1 : SubtotalLevel;
    }

    private sealed class AggregateBucket
    {
        private double _mean;
        public int Count { get; private set; }

        public double Sum { get; private set; }

        /// <summary>仅在所有参与求和的值都能无损保留为十进制数时提供金额，否则沿用浮点聚合。</summary>
        internal decimal? DecimalSum { get; private set; } = 0;

        public double? Minimum { get; private set; }

        public double? Maximum { get; private set; }

        public void Add(double? value, MatrixAggregateKind kind, decimal? amount = null)
        {
            if (kind == MatrixAggregateKind.Count)
            {
                Count++;
                Sum++;
                Minimum = Minimum is null ? 1 : Math.Min(Minimum.Value, 1);
                Maximum = Maximum is null ? 1 : Math.Max(Maximum.Value, 1);
                return;
            }

            if (value is null)
            {
                return;
            }

            if (kind == MatrixAggregateKind.Sum) AddSum(value.Value, amount);
            if (kind == MatrixAggregateKind.Average) _mean = CombineMeans(_mean, Count, value.Value, 1);
            Count++;
            Minimum = Minimum is null ? value : Math.Min(Minimum.Value, value.Value);
            Maximum = Maximum is null ? value : Math.Max(Maximum.Value, value.Value);
        }

        /// <summary>按当前聚合策略合并明细桶；平均使用原记录数量作为权重，避免小计重复平均。</summary>
        public void Merge(AggregateBucket source, MatrixAggregateKind kind)
        {
            if (kind == MatrixAggregateKind.Sum) AddSum(source.Sum, source.DecimalSum);
            if (kind == MatrixAggregateKind.Average) _mean = CombineMeans(_mean, Count, source._mean, source.Count);
            Count += source.Count;
            if (source.Minimum is not null)
            {
                Minimum = Minimum is null ? source.Minimum : Math.Min(Minimum.Value, source.Minimum.Value);
            }

            if (source.Maximum is not null)
            {
                Maximum = Maximum is null ? source.Maximum : Math.Max(Maximum.Value, source.Maximum.Value);
            }
        }

        public double? GetValue(MatrixAggregateKind kind)
        {
            return kind switch
            {
                MatrixAggregateKind.Sum => Count == 0 ? null : Sum,
                MatrixAggregateKind.Count => Count,
                MatrixAggregateKind.Average => Count == 0 ? null : _mean,
                MatrixAggregateKind.Minimum => Minimum,
                MatrixAggregateKind.Maximum => Maximum,
                _ => null,
            };
        }

        /// <summary>明细和小计共用累加规则。金额超出 Decimal 范围时，仍保留已有的有限浮点值。</summary>
        private void AddSum(double value, decimal? amount)
        {
            Sum = AddFinite(Sum, value);
            try { DecimalSum += amount; }
            catch (OverflowException) { DecimalSum = null; }
        }

        /// <summary>求和超出double有限范围时明确失败，避免把Infinity写入文字或结构化输出。</summary>
        private static double AddFinite(double left, double right)
        {
            double result = left + right;
            return double.IsFinite(result) ? result : throw new ReportLayoutException("Matrix 求和结果超出有限数值范围。");
        }

        /// <summary>按原记录数量合并均值，同号用差值、异号用加权项，避免总和或相反符号差值溢出。</summary>
        private static double CombineMeans(double left, int leftCount, double right, int rightCount)
        {
            if (leftCount == 0) return right;
            if (rightCount == 0 || left == right) return left;
            double total = (double)leftCount + rightCount;
            return Math.Sign(left) == Math.Sign(right)
                ? left + (right - left) * (rightCount / total)
                : left * (leftCount / total) + right * (rightCount / total);
        }
    }
}
