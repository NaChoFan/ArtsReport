using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State.Wizard;

/// <summary>报表向导的临时选择。只读取现有字段架构或内嵌 JSON，取消前不写模板、不访问数据库或文件。</summary>
internal sealed partial class ReportWizardModel
{
    /// <summary>向导开启时实际启用的数据源。切换文档后必须重新创建。</summary>
    internal IReadOnlyList<ReportDataSource> Sources { get; private set; }

    /// <summary>当前数据带引用，未选中时不允许提交。</summary>
    internal ReportDataSource? Source { get; private set; }

    /// <summary>当前可选字段及显示名，保留模板顺序。</summary>
    internal List<string> Available { get; } = [];

    /// <summary>勾选列及最终显示顺序。每列最多出现一次。</summary>
    internal List<string> Selected { get; } = [];

    /// <summary>报表页面标题。按静态文字处理，不执行其中的方括号内容。</summary>
    internal string Title { get; set; } = "明细报表";

    /// <summary>用于排序和分组的字段名。空值表示不分组。</summary>
    internal string GroupBy { get; set; } = "";

    /// <summary>生成总计或分组小计的数值字段。空值表示不汇总。</summary>
    internal string Sum { get; set; } = "";

    /// <summary>使用 A4 横向纸张。纵向留给列数较少的报表。</summary>
    internal bool Landscape { get; set; }

    /// <summary>是否将字段按标签和值逐行排列，适用于每条记录字段较长的清单。</summary>
    internal bool Cards { get; set; }

    /// <summary>是否只替换空白初始页。含任何组件或水印时禁止替换。</summary>
    internal bool ReplaceBlank { get; set; }

    /// <summary>建立本次选择并装入首个可用数据源。</summary>
    /// <param name="report">设计器当前模板，保留源对象标识以检查过期操作。</param>
    internal ReportWizardModel(ReportDocument report)
    {
        _owner = report;
        Sources = report.DataSources.Where(s => s.Enabled).ToArray();
        if (Sources.Count != 0) Choose(Sources[0]);
    }

    /// <summary>切换数据源并移除旧源的字段、分组及汇总设置，优先选取前六个字段。</summary>
    /// <param name="source">来自当前模板的启用数据源。</param>
    internal void Choose(ReportDataSource source)
    {
        if (!Sources.Contains(source)) throw new ArgumentException("数据源不属于当前向导。", nameof(source));
        Source = source;
        DetailRelation = null;
        Selected.Clear();
        Available.Clear();
        GroupBy = Sum = "";
        foreach (var field in source.Fields.Where(f => f.Enabled)) Add(field.Name);
        if (source.Fields.Count == 0 && source.Kind == ReportDataSourceKind.Json && string.IsNullOrWhiteSpace(source.Query))
            ReadEmbeddedColumns(source.Source);
        Selected.AddRange(Available.Take(6));
    }

    /// <summary>只从内嵌对象或对象数组读取简单属性名，排除对象、数组和表达式片段；忽略无法解析的架构。</summary>
    /// <param name="json">模板已包含的 JSON，最多检查前 100 条记录，路径和网址不读取。</param>
    private void ReadEmbeddedColumns(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 2_000_000 || json.TrimStart()[0] is not ('[' or '{')) return;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            IEnumerable<JsonElement> rows = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().Take(100) : [root];
            foreach (var row in rows)
            {
                if (row.ValueKind != JsonValueKind.Object) continue;
                foreach (var property in row.EnumerateObject())
                    if (property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) Add(property.Name);
            }
        }
        catch (JsonException) { /* 由数据源编辑器诊断输入，不把无效 JSON 当作字段名。 */ }
    }

    /// <summary>只接纳简单字段标识符，向导不会拼接任意输入为表达式。</summary>
    /// <param name="field">来自架构或内嵌数据的字段名。</param>
    private void Add(string field)
    {
        if (!string.IsNullOrWhiteSpace(field) && field.All(c => char.IsLetterOrDigit(c) || c == '_') &&
            !Available.Contains(field, StringComparer.OrdinalIgnoreCase)) Available.Add(field);
    }

    /// <summary>切换一列，移除列时一并解除相关的分组和合计。</summary>
    /// <param name="field">当前源提供的列名。</param>
    internal void Toggle(string field)
    {
        if (!Available.Contains(field)) return;
        if (!Selected.Remove(field)) Selected.Add(field);
        else
        {
            if (GroupBy == field) GroupBy = "";
            if (Sum == field) Sum = "";
        }
    }

    /// <summary>在已选列范围内交换两个相邻位置。</summary>
    /// <param name="field">需要移动的字段。</param>
    /// <param name="step">向上为 -1，向下为 1。</param>
    internal void Move(string field, int step)
    {
        int i = Selected.IndexOf(field), target = i + step;
        if (i < 0 || target < 0 || target >= Selected.Count || step is not (-1 or 1)) return;
        (Selected[i], Selected[target]) = (Selected[target], Selected[i]);
    }

    /// <summary>取得用户可读的表头，未提供显示名时使用字段本名。</summary>
    /// <param name="field">选中的内部字段名。</param>
    /// <returns>适合以纯文本显示的列标题。</returns>
    internal string Caption(string field)
    {
        var item = Source?.Fields.FirstOrDefault(f => f.Name == field);
        return !string.IsNullOrWhiteSpace(item?.DisplayName) ? item.DisplayName :
            !string.IsNullOrWhiteSpace(item?.Alias) ? item.Alias : field;
    }

    /// <summary>在提交前重新核对源、字段和布局容量，拒绝过期选择或未绑定的统计。</summary>
    /// <param name="report">当前打开的模板。</param>
    /// <returns>需要修正的第一处问题，空字符串表示可生成。</returns>
    internal string Validate(ReportDocument report)
    {
        if (!ReferenceEquals(report, _owner)) return "文档已切换，请重新打开向导。";
        if (Source is null || !Source.Enabled) return "请先选择数据源或提供样本。";
        if (Sample is null && !report.DataSources.Contains(Source)) return "原数据源已移除，请重新打开向导。";
        if (Sample is not null && !CanImport(Source.Name)) return "模板已有同名或启用的数据源，请重新打开向导。";
        if (!ReportFieldReference.CanQualifySource(Source.Name)) return "数据源名称与表达式语法冲突，请先修改内部名称。";
        if (string.IsNullOrWhiteSpace(Title)) return "请填写报表标题。";
        if (Selected.Count == 0 || Selected.Count > (Cards ? 14 : Landscape ? 12 : 8))
            return "请至少选择 1 个字段。纵表最多 8 列、横表 12 列，卡片最多 14 项。";
        // 再取一次当前源的列，避免宿主在向导开启期间禁用或改名字段后仍然提交旧表达式。
        var snapshot = new ReportWizardModel(Sample is null ? report : new ReportDocument { DataSources = [Source] });
        if (snapshot.Source != Source) snapshot.Choose(Source);
        if (Selected.Any(f => !Available.Contains(f) || !snapshot.Available.Contains(f)) || Selected.Distinct().Count() != Selected.Count ||
            GroupBy.Length > 0 && !Selected.Contains(GroupBy) || Sum.Length > 0 && !Selected.Contains(Sum))
            return "字段选择已变化，请重新选择。";
        return ValidateDetail(report);
    }
}
