using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout.Tables.ManualBuild;

/// <summary>将已核对的行列投影展开为一次准备专用的表格。源模板、单元格和关联记录均保持只读。</summary>
internal sealed class ManualTableExpansion
{
    /// <summary>在构造笛卡尔积前限制总格数，同时约束单轴和索引常量，避免极端声明耗尽内存。</summary>
    internal const int MaximumCells = 250_000;
    private readonly ReportLayoutOptions _options;
    private readonly ManualTablePlan _plan;
    private readonly ReportDocument _document;
    private readonly List<ManualTableAxis> _rows = [], _columns = [];
    private readonly List<List<(int Column, int Span)>> _positions = [];
    private readonly Dictionary<string, (int Count, decimal Sum)> _totals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _knownCells;
    private List<ReportDataField> _fields = [];
    private int _lastGroup;

    /// <summary>保存源表及分页配置，仅展开与本次记录有关的行列。</summary>
    /// <param name="source">声明了事件的设计表格。</param>
    /// <param name="plan">完整匹配的静态规则。</param>
    /// <param name="options">提供当前数据、外层主表行及取消令牌。</param>
    private ManualTableExpansion(TableObject source, ManualTablePlan plan, ReportLayoutOptions options)
    {
        _options = options;
        _plan = plan;
        _document = options.TableContext.Report!;
        _knownCells = source.Rows.SelectMany(row => row.Cells).Select(cell => cell.Name)
            .OfType<string>().Where(name => name.Length > 0).ToHashSet(StringComparer.Ordinal);
        Output = new()
        {
            Name = source.Name, Left = source.Left, Top = source.Top, Height = 0, CanBreak = source.CanBreak,
            VerticalPagination = source.VerticalPagination, HorizontalPagination = source.HorizontalPagination,
            HeaderColumnCount = source.HeaderColumnCount, HeaderRowCount = source.HeaderRowCount,
            RepeatHeader = source.RepeatHeader, RepeatColumnHeaders = source.RepeatColumnHeaders,
            RepeatRowHeaders = source.RepeatRowHeaders, PageOrder = source.PageOrder, WrappedGap = source.WrappedGap,
        };
        BuildAxes(source);
        if ((long)_rows.Count * _columns.Count > MaximumCells || _rows.Count > MaximumCells || _columns.Count > MaximumCells)
            throw new ReportLayoutException($"表格“{source.Name}”的 ManualBuild 结果超过 {MaximumCells} 个单元格。");
        if (_rows.Exists(row => row.Index >= source.Rows.Count) || _columns.Exists(col => col.Index >= source.Columns.Count))
            throw new ReportLayoutException($"表格“{source.Name}”的 ManualBuild 引用了不存在的设计行或列。");
        BuildGrid(source);
    }

    /// <summary>获取一次性展开的行高、列宽、可见格及分页配置，原格样式与子项只读复用。</summary>
    internal TableObject Output { get; }

    /// <summary>只有按列完整输出的动态表允许将面板继续排到当前页下方。</summary>
    internal bool HasDynamicColumns => _plan.ByColumn;

    /// <summary>按字典字段展开的原生表必须在自动列宽阶段就预留字形外伸，不能等待缩窄后的行高计算。</summary>
    internal bool MeasureFieldCells => _plan.FieldCells is not null && _options.TextMeasurer is IReportFontMetricsProvider;

    /// <summary>普通表格直接返回空。存在活动绑定时必须完整识别，不能输出未构建的设计行。</summary>
    /// <param name="table">待布局的设计表格。</param>
    /// <param name="options">当前报表及数据上下文。</param>
    /// <returns>本次动态行列映射，静态表格为空。</returns>
    /// <exception cref="ReportLayoutException">活动绑定存在歧义，或事件内容超出只读协议时拒绝。</exception>
    internal static ManualTableExpansion? Create(TableObject table, ReportLayoutOptions options)
    {
        if (table.ScriptEvents.Count == 0) return null;
        var bindings = table.ScriptEvents.Where(item => string.Equals(item.EventName, "ManualBuild", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(item.Code)).ToArray();
        if (bindings.Length == 0) return null;
        var report = options.TableContext.Report;
        var plan = bindings.Length == 1 && report is not null ? ManualTableParser.Parse(report.ScriptCode, table.Name, bindings[0].Code,
            report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>()
                .SelectMany(item => item.ScriptEvents.Where(evt => string.Equals(evt.EventName, "ManualBuild", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(evt.Code)).Select(evt => (item.Name, evt.Code)))) : null;
        if (plan is null) throw new ReportLayoutException($"表格“{table.Name}”的 ManualBuild 不符合受支持的只读行列构建规则，不能把设计行列作为最终报表输出。");
        return new(table, plan, options);
    }

    /// <summary>在自动列宽确定后按比例收窄，随后由统一的行高计算器按新宽度测量文字。</summary>
    /// <param name="component">实际表格布局对象。</param>
    internal void FitWidth(LayoutComponent component)
    {
        if (!_plan.FitToPage || component.Content is not TableLayoutContent content) return;
        double available = _options.TableContext.Width - Math.Max(0, Output.Left);
        if (available <= 0 || component.Bounds.Width <= available) return;
        content.ColumnWidths = content.ResolveColumnWidths(available).ToList();
        content.PreserveColumnWidths = true;
        content.ColumnsShrunkToPage = true;
        component.Bounds = component.Bounds with { Width = available };
    }

    /// <summary>固定索引使用原顺序，数据模式则只在指定轴枚举记录，不修改数据带正在使用的上下文。</summary>
    /// <param name="source">提供原始行列数及字段格名称。</param>
    private void BuildAxes(TableObject source)
    {
        if (_plan.Source is not string name)
        {
            _rows.AddRange(_plan.Rows.Select(index => new ManualTableAxis(index)));
            _columns.AddRange(_plan.Columns.Select(index => new ManualTableAxis(index)));
            return;
        }
        ReportDataTable data = RequireData(name);
        IReadOnlyList<ReportDataRow> records = data.Rows;
        if (_plan.Parent is string parent)
        {
            var context = _options.ExecutionContext;
            if (context.CurrentRow is null || !string.Equals(context.CurrentDataSourceName, parent, StringComparison.OrdinalIgnoreCase))
                throw new ReportLayoutException($"表格“{source.Name}”的 ManualBuild 缺少主表“{parent}”当前行。");
            records = Relation(parent, data).FindChildren(context.CurrentRow);
        }

        if (_plan.FieldCells is { } cells)
        {
            if (source.Rows.Count < 2 || source.Rows[0].Cells.FirstOrDefault()?.Name != cells.Header
                || source.Rows[1].Cells.FirstOrDefault()?.Name != cells.Body)
                throw new ReportLayoutException($"表格“{source.Name}”的 ManualBuild 指定的标题格或数据格不存在。");
            _fields = _document.DataSources.FirstOrDefault(item => item.Name == name && item.Enabled)?.Fields.Where(field => field.Enabled).ToList() ?? [];
            if (_fields.Count == 0) throw new ReportLayoutException($"表格“{source.Name}”的 ManualBuild 需要数据源“{name}”的字段定义。");
            _columns.AddRange(Enumerable.Repeat(new ManualTableAxis(0), _fields.Count));
            _rows.Add(new(0));
            foreach (var row in records) Append(_rows, new(1, name, row));
            return;
        }

        var fixedAxis = _plan.ByColumn ? _rows : _columns;
        int count = _plan.ByColumn ? source.Rows.Count : source.Columns.Count;
        for (int i = 0; i < count; i++) fixedAxis.Add(new(i));
        if (_plan.Detail is not string child)
        {
            AppendGroup(records, name, 0, null);
            return;
        }
        var index = Relation(name, RequireData(child));
        int group = 0;
        foreach (var master in records)
        {
            _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            AppendGroup(index.FindChildren(master), child, group++, master);
        }
    }

    /// <summary>逐个追加表头、明细和表尾，同一主记录下的合计在组间独立。</summary>
    /// <param name="records">当前分组已筛选的数据行。</param>
    /// <param name="name">明细源。</param>
    /// <param name="group">从零起算的分组序号。</param>
    /// <param name="master">仅嵌套循环提供主记录。</param>
    private void AppendGroup(IReadOnlyList<ReportDataRow> records, string name, int group, ReportDataRow? master)
    {
        var axis = _plan.ByColumn ? _columns : _rows;
        foreach (int index in _plan.Prefix) Append(axis, new(index, _plan.Source, master, group));
        foreach (int index in _plan.DetailHeaders) Append(axis, new(index, _plan.Source, master, group));
        foreach (var row in records)
        {
            bool pageBreak = _plan.Break is { } condition && row.Get(condition.Field) is string value && value == condition.Value;
            Append(axis, new(_plan.Body, name, row, group, pageBreak));
        }
        foreach (int index in _plan.Suffix) Append(axis, new(index, _plan.Source, master, group));
    }

    /// <summary>每个记录在分配前检查取消和展开预算，限制主从连接导致的重复膨胀。</summary>
    /// <param name="axis">正在填充的行或列。</param>
    /// <param name="entry">下一项输出的来源。</param>
    private void Append(List<ManualTableAxis> axis, ManualTableAxis entry)
    {
        _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        int other = ReferenceEquals(axis, _rows) ? _columns.Count : _rows.Count;
        if (axis.Count >= MaximumCells / Math.Max(1, other))
            throw new ReportLayoutException($"表格“{Output.Name}”的 ManualBuild 结果超过 {MaximumCells} 个单元格。");
        axis.Add(entry);
    }

    /// <summary>数据只能来自本次已绑定的运行表，不按模板内容发起连接。</summary>
    /// <param name="name">脚本声明的字典名称。</param>
    /// <returns>已绑定且未禁用的表，找不到时明确报告缺失来源。</returns>
    private ReportDataTable RequireData(string name)
    {
        if (_document.DataSources.Any(item => item.Name == name && !item.Enabled)
            || !_options.ExecutionContext.TryGetTable(name, out var data) || data is null)
            throw new ReportLayoutException($"表格“{Output.Name}”的 ManualBuild 缺少已启用的数据源“{name}”。");
        return data;
    }

    /// <summary>按启用的唯一主从关系复用布局引擎的复合键索引，禁止缺失关系时回退到整表。</summary>
    /// <param name="parent">主数据源名。</param>
    /// <param name="child">已授权的明细表。</param>
    /// <returns>可按主表行查询的明细索引。</returns>
    private ReportDataRelationIndex Relation(string parent, ReportDataTable child)
    {
        var relations = _document.DataRelations.Where(item => item.Enabled && item.ParentDataSourceName == parent
            && item.ChildDataSourceName == child.Name).ToArray();
        if (relations.Length == 1 && new ReportDataRelationIndex(relations[0], child) is { IsValid: true } index) return index;
        throw new ReportLayoutException($"表格“{Output.Name}”的 ManualBuild 需要“{parent}”到“{child.Name}”的唯一有效关系。");
    }

    /// <summary>按物理列号选择紧凑格，合并标题覆盖重复的子列，下一组从重新出现的起始索引开始。</summary>
    /// <param name="source">原表的设计网格。</param>
    private void BuildGrid(TableObject source)
    {
        double fallback = (source.Width - source.Columns.Sum(item => item.Width)) / Math.Max(1, source.Columns.Count(item => item.Width == 0));
        if (fallback <= 0) fallback = source.Width / Math.Max(1, source.Columns.Count);
        foreach (var axis in _columns)
        {
            TableColumn original = source.Columns[axis.Index];
            Output.Columns.Add(new()
            {
                Width = original.Width > 0 ? original.Width : fallback, AutoSize = original.AutoSize, Name = original.Name,
                MinWidth = original.MinWidth, MaxWidth = original.MaxWidth,
                PageBreak = original.PageBreak || axis.PageBreak, KeepColumns = original.KeepColumns,
            });
        }
        Output.Width = Output.Columns.Sum(column => column.Width);
        var templates = BuildAnchors(source);
        foreach (var axis in _rows)
        {
            _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            var original = source.Rows[axis.Index];
            var row = new TableRow
            {
                Height = original.Height, MinHeight = original.MinHeight, MaxHeight = original.MaxHeight, Name = original.Name,
                AutoSize = original.AutoSize, PageBreak = original.PageBreak || axis.PageBreak, KeepRows = original.KeepRows,
            };
            List<(int, int)> positions = [];
            for (int col = 0; col < _columns.Count;)
            {
                int start = _columns[col].Index;
                if (!templates[axis.Index].TryGetValue(start, out TableCell? cell)) { col++; continue; }
                int span = 1;
                // 例如重复打印若干个月份列后打印合计列，二者共同被年度标题覆盖。
                if (cell.ColumnSpan > 1)
                {
                    while (col + span < _columns.Count && _columns[col + span].Index >= _columns[col + span - 1].Index
                        && _columns[col + span].Index - start < cell.ColumnSpan) span++;
                }
                row.Cells.Add(cell);
                positions.Add((col, span));
                col += span;
            }
            _positions.Add(positions);
            Output.Rows.Add(row);
            Output.Height += row.Height;
        }
    }

    /// <summary>将紧凑网格还原为锚格索引。被上行覆盖的位置在后续行中不创建第二个单元格。</summary>
    /// <param name="source">原模板，设计列必须覆盖所有可见锚格。</param>
    /// <returns>按行、列索引查找的原始可见格。</returns>
    private static List<Dictionary<int, TableCell>> BuildAnchors(TableObject source)
    {
        var result = new List<Dictionary<int, TableCell>>();
        var until = new int[source.Columns.Count];
        for (int row = 0; row < source.Rows.Count; row++)
        {
            int column = 0;
            Dictionary<int, TableCell> positions = [];
            foreach (var cell in source.Rows[row].Cells)
            {
                while (column < until.Length && until[column] > row) column++;
                if (cell.ColumnSpan < 1 || cell.ColumnSpan > until.Length - column || cell.RowSpan < 1 || cell.RowSpan > source.Rows.Count - row)
                    throw new ReportLayoutException($"表格“{source.Name}”的 ManualBuild 设计格跨越了边界。");
                positions.Add(column, cell);
                for (int i = 0; i < cell.ColumnSpan; i++) until[column++] = row + cell.RowSpan;
            }
            result.Add(positions);
        }
        return result;
    }

    /// <summary>一次只切换当前单元格的数据行，保留现有格式、条件与子对象求值路径。异常和取消也会还原外层上下文。</summary>
    /// <param name="row">输出行号。</param>
    /// <param name="ordinal">当前行中的可见格索引。</param>
    /// <param name="render">按原格计算布局内容的回调。</param>
    /// <returns>冻结了正文和合并跨度的布局单元格。</returns>
    internal TableLayoutCell Render(int row, int ordinal, Func<TableLayoutCell> render)
    {
        var (col, span) = _positions[row][ordinal];
        var axis = _plan.ByColumn ? _columns[col] : _rows[row];
        var context = _options.ExecutionContext;
        var previous = (context.CurrentDataSourceName, context.CurrentRow, _options.EvaluateExpression);
        var cell = Output.Rows[row].Cells[ordinal];
        if (axis.Group != _lastGroup) { _totals.Clear(); _lastGroup = axis.Group; }
        try
        {
            if (axis.Record is not null)
            {
                context.CurrentDataSourceName = axis.Source;
                context.CurrentRow = axis.Record;
            }
            object? raw = null;
            _options.EvaluateExpression = (expression, current) =>
            {
                _options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (!TryResolve(expression, row, col, out var value))
                    value = previous.EvaluateExpression is null ? expression : previous.EvaluateExpression(expression, current);
                // 使用单元格自己的原始值累计，货币格式、舍入及后续子对象求值都不能反向影响合计。
                if (expression == cell.Expression) raw = value;
                return value;
            };
            var result = render();
            result.ColumnSpan = span;
            if (_plan.FieldCells is not null)
            {
                var field = _fields[col];
                result.Text = axis.Record is null ? string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias
                    : Convert.ToString(axis.Record.Get(field.Name), CultureInfo.CurrentCulture) ?? "";
                result.PreserveText = true;
            }
            if (cell.Name is { Length: > 0 } name && axis.Record is not null)
            {
                var total = _totals.GetValueOrDefault(name);
                decimal.TryParse(raw is null ? result.Text : Convert.ToString(raw, CultureInfo.CurrentCulture),
                    NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.CurrentCulture, out decimal amount);
                _totals[name] = (total.Count + 1, total.Sum + amount);
            }
            return result;
        }
        finally
        {
            (context.CurrentDataSourceName, context.CurrentRow, _options.EvaluateExpression) = previous;
        }
    }

    /// <summary>仅补充循环计数器、乘法及按已输出单元格名称的汇总，其他表达式交给原求值器。</summary>
    /// <param name="expression">原始格表达式或混合文本中的单段。</param>
    /// <param name="row">输出行号。</param>
    /// <param name="column">输出列号。</param>
    /// <param name="value">成功时为静态计算值。</param>
    /// <returns>是否完整匹配表格专用表达式。</returns>
    private bool TryResolve(string expression, int row, int column, out object? value)
    {
        value = null;
        string code = expression.Trim();
        if (code.StartsWith('[') && code.EndsWith(']')) code = code[1..^1].Trim();
        if (_plan.Counters is { } names)
        {
            int y = row < 2 ? row : row - 1;
            if (code == names.Column) value = column;
            else if (code == names.Row) value = y;
            else if (code.Split('*', StringSplitOptions.TrimEntries) is [var left, var right]
                && left == names.Column && right == names.Row) value = y * column;
            return value is not null;
        }
        int open = code.IndexOf('(');
        if (open < 1 || !code.EndsWith(')') || code[..open] is not ("Count" or "Sum")) return false;
        string target = code[(open + 1)..^1].Trim();
        if (target.Length == 0 || !target.All(c => c == '_' || char.IsLetterOrDigit(c))) return false;
        if (!_knownCells.Contains(target))
            throw new ReportLayoutException($"表格“{Output.Name}”的 ManualBuild 汇总引用了不存在的单元格“{target}”。");
        var total = _totals.GetValueOrDefault(target);
        value = code[..open] == "Count" ? total.Count : total.Sum;
        return true;
    }
}
