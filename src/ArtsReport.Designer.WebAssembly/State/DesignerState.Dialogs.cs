using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using System.Globalization;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>运行参数页先加载主框，再使用主框的实际选中项查询明细。模板中的候选缓存不能替代本次业务记录。</summary>
    /// <param name="page">需要显示的参数页。</param>
    /// <param name="values">仅在本次对话框中使用的输入。不会回写设计稿。</param>
    /// <returns>按成员路径索引的实际选项及本次联动的初始选择。</returns>
    internal async Task<Dictionary<string, string[]>> GetDialogChoicesAsync(ReportDialogElement page, Dictionary<string, string> values)
    {
        var choices = new Dictionary<string, string[]>();
        var controls = page.Controls.Where(item => item.Kind is "CheckedListBoxControl" or "ComboBoxControl");
        foreach (var input in controls.OrderByDescending(item => item.Get("DetailControl") is { Length: > 0 }))
        {
            string path = input.InputPath()!;
            string[] options = await GetDialogItemsAsync(input, values);
            choices.Add(path, options);
            if (input.Kind == "ComboBoxControl" && !options.Contains(values.GetValueOrDefault(path), StringComparer.Ordinal))
                values[path] = options.FirstOrDefault() ?? "";
        }
        return choices;
    }

    /// <summary>从本次预览快照或已内嵌的 JSON 提取候选项，沿明细行查询父表，不读取未授权的数据源。</summary>
    /// <param name="input">当前模板的数据复选列表或下拉框。</param>
    /// <param name="values">同页临时输入，联动的明细列表只取已选主表对应的记录。</param>
    /// <returns>按出现顺序去重的值。缺少快照或列名时返回空列表。</returns>
    internal async Task<string[]> GetDialogItemsAsync(ReportDialogElement input, IReadOnlyDictionary<string, string>? values = null)
    {
        if (input.Kind is not ("CheckedListBoxControl" or "ComboBoxControl") || input.Get("DataColumn") is not { } column)
            return [];
        var owner = Report;
        if (!HasPreviewData && (_requiresPreviewData || owner.DataSources.Where(source => source.Enabled).Any(source =>
            source.Kind != ReportDataSourceKind.Json || !string.IsNullOrWhiteSpace(source.Query) ||
            source.Source?.TrimStart() is not (['[', ..] or ['{', ..])))) return [];
        int version = _previewDataVersion;
        var context = await ResolvePreviewDataAsync(owner, false);
        EnsurePreviewDataVersion(version);
        var table = ReportFieldReference.FindSource(column, context.Tables, t => t.Name);
        if (table is null) return [];
        string path = column[(table.Name.Length + 1)..];
        var navigator = new ReportRelationNavigator(context, owner.DataRelations);
        IEnumerable<ReportDataRow> rows = table.Rows;
        if (input.Kind == "ComboBoxControl" && owner.Dialogs.Find(page => page.Controls.Contains(input))?.Controls
            .Find(control => control.Kind == "ComboBoxControl" && control.Get("DetailControl") == input.Name) is { } master)
        {
            if (values is null || !values.TryGetValue(master.InputPath()!, out string? choice) || string.IsNullOrEmpty(choice) ||
                ReportDialogCascade.FindRelation(owner, master, input) is not { } relation) return [];
            string field = master.Get("DataColumn")![(relation.ParentDataSourceName.Length + 1)..];
            rows = rows.Where(row => navigator.MatchesParent(relation, row, field, choice));
        }
        return rows.Select(row => row.TryGet(path, out var value) ? value : navigator.Resolve(table.Name, row, path))
            .Select(field => Convert.ToString(field, CultureInfo.InvariantCulture) ?? "")
            .Where(text => text.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>只在设计者明确选择更新默认值时写入表单，整批变更作为一次撤销操作。</summary>
    /// <param name="values">以当前表单控件的完整成员路径索引的文本，不接受任意属性名。</param>
    internal void SetDialogDefaults(IReadOnlyDictionary<string, string> values)
    {
        bool changed = false;
        foreach (var input in Report.Dialogs.SelectMany(page => page.Controls))
        {
            // 列表的客户名等业务值仅用于本轮预览，绝不写入表单默认值。
            if (input.Kind is "CheckedListBoxControl" or "ComboBoxControl") continue;
            if (input.InputPath() is not { } path || !values.TryGetValue(path, out string? value)) continue;
            string property = input.InputMember()!;
            if (value == input.Get(property)) continue;
            if (!changed) CaptureEditSnapshot();
            changed = true;
            SetDialogProperty(input, property, value);
        }
        if (changed) MarkChanged();
    }

    /// <summary>数据字典改名时同步对话框的直接字段引用，避免原先配置的筛选失效。</summary>
    /// <param name="source">原始表名。</param>
    /// <param name="field">本次变更的字段，空值表示表本身改名。</param>
    /// <param name="replacement">新的表名或字段名。</param>
    private void RenameDialogColumn(string source, string? field, string replacement)
    {
        foreach (var input in Report.Dialogs.SelectMany(page => page.Controls))
        {
            if (input.Get("DataColumn") is not { } column || !column.StartsWith(source + ".", StringComparison.OrdinalIgnoreCase)) continue;
            if (field is null) SetDialogProperty(input, "DataColumn", replacement + column[source.Length..]);
            else if (column[(source.Length + 1)..].Equals(field, StringComparison.OrdinalIgnoreCase))
                SetDialogProperty(input, "DataColumn", source + "." + replacement);
        }
    }
}
