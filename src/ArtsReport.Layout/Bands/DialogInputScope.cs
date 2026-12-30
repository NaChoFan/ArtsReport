using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>在一次报表准备中解析输入值和与其关联的行筛选，不改写模板默认值及原始业务表。</summary>
internal sealed class DialogInputScope
{
    private readonly List<(string Column, string Operation, object Value)> _filters = [];
    private readonly Dictionary<string, object?> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly ReportExecutionContext _context;
    private readonly ReportRelationNavigator _navigator;
    private readonly List<(ReportDataRelation Relation, string Field, string Choice)> _parents = [];
    private readonly Dictionary<ReportBand, HashSet<ReportDataRow>> _visibleMasters = [];

    /// <summary>按控件完整路径读取宿主参数，未指定时取模板默认值。输入格式无效时在排版前失败。</summary>
    /// <param name="report">本次准备的对话框和关系声明。</param>
    /// <param name="context">此次运行的参数与父表关系解析上下文。</param>
    /// <param name="navigator">与当前数据带共享的主表索引。</param>
    internal DialogInputScope(ReportDocument report, ReportExecutionContext context, ReportRelationNavigator navigator)
    {
        _context = context;
        _navigator = navigator;
        foreach (var page in report.Dialogs)
        {
            bool visible = page.IsActive(IsChecked);
            _values[page.Name + ".Visible"] = visible;
            foreach (var toggle in page.Controls.Where(input => input.Kind == "CheckBoxControl"))
            {
                string path = toggle.InputPath()!;
                object? value = visible && context.Parameters.TryGet(path, out var argument) ? argument : toggle.Get("Checked");
                if (!bool.TryParse(value?.ToString() ?? "false", out var enabled))
                    throw new ReportLayoutException($"复选框 {path} 只接受布尔值。");
                if (!_values.TryAdd(path, visible && enabled)) throw new ReportLayoutException($"对话框输入名称重复：{path}。");
            }
            AddInputs(page, visible);
            if (visible) BindCascades(report, page);
        }
        foreach (var (relation, _, _) in _parents) BindVisibleMasters(report, relation);
    }

    /// <summary>选定明细后，嵌套主带只展示仍有匹配明细的主行。同源的独立清单不受影响。</summary>
    private void BindVisibleMasters(ReportDocument report, ReportDataRelation relation)
    {
        var masters = report.Pages.SelectMany(page => page.Bands.Where(parent =>
            parent.Kind == ReportBandKind.Data &&
            string.Equals(parent.DataSourceName, relation.ParentDataSourceName, StringComparison.OrdinalIgnoreCase) &&
            page.Bands.Any(detail => BandLayoutPlanner.IsDetailOf(detail, parent) &&
                string.Equals(detail.DataSourceName, relation.ChildDataSourceName, StringComparison.OrdinalIgnoreCase))))
            .ToArray();
        if (masters.Length == 0 || !_context.TryGetTable(relation.ChildDataSourceName, out var table) || table is null) return;
        HashSet<ReportDataRow> visible = [];
        foreach (var child in table.Rows)
            if (MatchesFilters(table.Name, child) && _navigator.TryFindParent(relation, child, out var parent) && parent is not null)
                visible.Add(parent);
        foreach (var master in masters)
        {
            if (_visibleMasters.TryGetValue(master, out var rows)) rows.IntersectWith(visible);
            else _visibleMasters.Add(master, [.. visible]);
        }
    }

    /// <summary>主框可以只限制明细候选而不筛主表。选定明细后必须同时匹配关联的父行，以免同名明细跨主表混入。</summary>
    private void BindCascades(ReportDocument report, ReportDialogElement page)
    {
        foreach (var master in page.Controls.Where(item => item.Kind == "ComboBoxControl"))
        {
            if (master.Get("DetailControl") is not { Length: > 0 } name) continue;
            var detail = page.Controls.Find(item => item.Name == name);
            if (detail is null || ReportDialogCascade.FindRelation(report, master, detail) is not { } relation)
                throw new ReportLayoutException($"下拉框 {master.Name} 与 {name} 缺少唯一的主从关系。");
            if (!detail.IsActive(IsChecked) || _values[detail.InputPath()!] is null or "" ||
                string.Equals(detail.Get("AutoFilter"), "false", StringComparison.OrdinalIgnoreCase)) continue;
            if (!master.IsActive(IsChecked) || _values[master.InputPath()!] is null or "")
                throw new ReportLayoutException($"选择 {name} 的值前请先选择 {master.Name}。");
            string field = master.Get("DataColumn")![(relation.ParentDataSourceName.Length + 1)..];
            _parents.Add((relation, field, Convert.ToString(_values[master.InputPath()!], CultureInfo.InvariantCulture)!));
        }
    }

    /// <summary>仅响应已登记的复选框路径，条件引用不解析成员或调用脚本。</summary>
    private bool IsChecked(string path) => _values.TryGetValue(path, out object? value) && value is true;

    /// <summary>隐藏页和禁用控件保留可引用的默认值，忽略临时覆盖并跳过筛选。</summary>
    /// <param name="page">本轮输入表单。</param>
    /// <param name="visible">该页是否实际参与输入。</param>
    private void AddInputs(ReportDialogElement page, bool visible)
    {
        foreach (var input in page.Controls)
        {
            if (input.InputPath() is not { } path || input.Kind == "CheckBoxControl") continue;
            bool enabled = visible && input.IsActive(IsChecked);
            _values[input.Name + ".Enabled"] = enabled;
            object? value = enabled && _context.Parameters.TryGet(path, out var argument) ? argument : input.Get(input.InputMember()!);
            if (input.Kind == "CheckedListBoxControl")
            {
                // 未提供参数时保留无交互宿主的默认行为。对话框明确提交空列表时，没有行匹配，
                // 不能把用户取消所有勾选误当成允许输出整表。
                IEnumerable<string> items = value switch
                {
                    null => [],
                    string text => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries),
                    string[] selection => selection,
                    _ => throw new ReportLayoutException($"复选框输入 {path} 需要文本或字符串数组。"),
                };
                var selected = items.ToHashSet(StringComparer.Ordinal);
                value = value is null ? null : selected;
            }
            if (input.Kind == "DateTimePickerControl" && value is not DateTime)
            {
                if (!DateTime.TryParseExact(value as string, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    throw new ReportLayoutException($"日期输入 {path} 必须使用 yyyy-MM-dd 格式。");
                value = date;
            }
            if (!_values.TryAdd(path, value)) throw new ReportLayoutException($"对话框输入名称重复：{path}。");
            if (!enabled || value is null or "" || input.Get("DataColumn") is not { Length: > 0 } column ||
                string.Equals(input.Get("AutoFilter"), "false", StringComparison.OrdinalIgnoreCase)) continue;
            if (input.Kind == "ComboBoxControl")
                value = new HashSet<string>(StringComparer.Ordinal) { Convert.ToString(value, CultureInfo.InvariantCulture)! };
            _filters.Add((column, input.Get("FilterOperation") ?? "Equal", value));
        }
    }

    /// <summary>本轮脚本以外的表达式可访问的控件成员值。</summary>
    internal IReadOnlyDictionary<string, object?> Values => _values;

    /// <summary>同一源的多个输入条件按交集应用，其他源保持原选取范围。空字段不通过已设置的范围条件。</summary>
    /// <param name="band">本次筛选的带，按具体主带隔离联动的可见行范围。</param>
    /// <param name="row">尚未进行排序和汇总的候选业务记录。</param>
    /// <returns>所有适用的输入条件均成立时为真。</returns>
    internal bool Accepts(ReportBand band, ReportDataRow row) =>
        (!_visibleMasters.TryGetValue(band, out var rows) || rows.Contains(row)) && MatchesFilters(band.DataSourceName, row);

    private bool MatchesFilters(string? source, ReportDataRow row)
    {
        if (string.IsNullOrWhiteSpace(source)) return true;
        foreach (var (relation, field, choice) in _parents)
            if (relation.ChildDataSourceName.Equals(source, StringComparison.OrdinalIgnoreCase) &&
                !_navigator.MatchesParent(relation, row, field, choice)) return false;
        foreach (var (column, operation, expected) in _filters)
        {
            if (!column.StartsWith(source + ".", StringComparison.OrdinalIgnoreCase)) continue;
            string path = column[(source.Length + 1)..];
            if (!row.TryGet(path, out var field)) field = _context.ResolveRelatedFieldValue?.Invoke(source, row, path);
            if (field is null or DBNull) return false;
            if (expected is HashSet<string> selected)
            {
                if (!selected.Contains(Convert.ToString(field, CultureInfo.InvariantCulture)!)) return false;
                continue;
            }
            if (expected is DateTime && field is string text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                field = date;
            int comparison = ReportValueComparer.Instance.Compare(field, expected);
            bool match = operation switch
            {
                "GreaterThanOrEqual" => comparison >= 0,
                "LessThanOrEqual" => comparison <= 0,
                "Equal" => comparison == 0,
                _ => throw new ReportLayoutException($"不支持对话框筛选操作 {operation}。"),
            };
            if (!match) return false;
        }
        return true;
    }
}
