using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State.Wizard;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>在确认全部页面栏位完整且互不覆盖后一次提交，参数无效时保留原页面和撤销栈。</summary>
    /// <param name="page">属性面板所在的当前设计页。</param>
    /// <param name="count">由左至右的栏数，一栏为普通正文。</param>
    /// <param name="width">栏宽毫米数，零表示自动均分。</param>
    /// <param name="positions">可选的以逗号隔开的毫米起点，均相对于正文左边界。</param>
    /// <returns>成功时返回空值，失败时返回展示给用户的原因。</returns>
    internal string? SetPageColumns(ReportPage page, int count, double width, string? positions)
    {
        if (IsBusy || SelectedPage != page) return "页面已切换或正在处理其他操作。";
        if (!PageSettings.TryParseColumnPositions(positions, out var offsets)) return "各栏起点应填写用半角逗号分隔的毫米坐标。";
        var current = page.Settings;
        var draft = new PageSettings
        {
            Width = current.Width, LeftMargin = current.LeftMargin, RightMargin = current.RightMargin,
            ColumnCount = count, ColumnWidth = width, ColumnPositions = offsets,
        };
        if (draft.GetColumnError() is { } error) return error;
        if (current.ColumnCount == count && current.ColumnWidth == width && current.ColumnPositions.SequenceEqual(offsets))
            return null;
        CaptureEditSnapshot();
        current.ColumnCount = count;
        current.ColumnWidth = width;
        current.ColumnPositions = offsets;
        MarkChanged();
        return null;
    }

    /// <summary>为选中的数据带普通文本设置按绝对行号计算的水平位移。单次操作可完整撤销。</summary>
    /// <param name="text">直接放在数据带上的未锁定文本。</param>
    /// <param name="step">每行相对上一行的毫米偏移。零表示所有记录固定在设计位置。</param>
    internal void SetTextRowStep(TextObject text, double step)
    {
        if (IsBusy || text != SelectedComponent || text.IsLocked || text.GetType() != typeof(TextObject) ||
            SelectedBand is not { Kind: ReportBandKind.Data } band || !band.Components.Contains(text) ||
            !double.IsFinite(step) || text.RowStepX == step) return;
        CaptureEditSnapshot();
        text.RowStepX = step;
        MarkChanged();
    }

    /// <summary>为当前数据带提供层级和明细展开键。复用字典的消歧规则，缺少显式字段时仅从已内嵌的 JSON 推断。</summary>
    /// <param name="band">需要列出简单行键的数据带。</param>
    /// <returns>有效的相对字段路径；未绑定或已禁用的表不提供选择。</returns>
    internal string[] GetBandKeyFields(ReportBand band)
    {
        if (band.Kind != ReportBandKind.Data || band.DataSourceName is not { } source ||
            Report.FindDataSource(source) is not { Enabled: true } table) return [];
        if (table.Fields.Count == 0)
        {
            var draft = new ReportWizardModel(Report);
            draft.Choose(table);
            return draft.Available.ToArray();
        }
        return table.Fields.Where(field => field.Enabled && !string.IsNullOrWhiteSpace(field.Name))
            .Select(field => DesignerExpressionCatalog.FieldSnippet(table, field))
            .Where(path => path.Length > source.Length + 3)
            .Select(path => path[(source.Length + 2)..^1]).ToArray();
    }

    /// <summary>以一个撤销记录提交标识、父标识和缩进，避免只选一列时把无效层级写入设计稿。</summary>
    /// <param name="band">当前选中的数据带。</param>
    /// <param name="idColumn">唯一键列，既可传相对路径也可传带当前表名前缀的路径。</param>
    /// <param name="parentIdColumn">同表父键列；两列都留空时改回普通列表。</param>
    /// <param name="indent">每层缩进的毫米数。</param>
    internal void SetBandHierarchy(ReportBand band, string? idColumn, string? parentIdColumn, double indent)
    {
        if (IsBusy || band != SelectedBand || band.Kind != ReportBandKind.Data || SelectedPage?.Bands.Contains(band) != true) return;
        var id = ReportBandExpressionReferences.GetGroupFieldPath(idColumn, band.DataSourceName);
        var parent = ReportBandExpressionReferences.GetGroupFieldPath(parentIdColumn, band.DataSourceName);
        bool clear = id.Length == 0 && parent.Length == 0;
        if (!clear)
        {
            var fields = GetBandKeyFields(band);
            if (!fields.Contains(id) || !fields.Contains(parent) || string.Equals(id, parent, StringComparison.OrdinalIgnoreCase) ||
                !double.IsFinite(indent) || indent < 0) return;
        }
        string? key = clear ? null : $"{band.DataSourceName}.{id}";
        string? parentKey = clear ? null : $"{band.DataSourceName}.{parent}";
        double offset = clear ? 0 : indent;
        if (band.IdColumn == key && band.ParentIdColumn == parentKey && band.Indent == offset) return;
        CaptureEditSnapshot();
        band.IdColumn = key;
        band.ParentIdColumn = parentKey;
        band.Indent = offset;
        MarkChanged();
    }

    /// <summary>设置补齐所需的目标行数。仅直接依附于数据带的子带可补行，取消时保留原有带和组件。</summary>
    /// <param name="child">选中的子带。</param>
    /// <param name="target">希望输出的最低行数；零表示恢复普通子带。</param>
    internal void SetBandCompletion(ReportBand child, int target)
    {
        if (IsBusy || child != SelectedBand || child.Kind != ReportBandKind.Child || SelectedPage is not { } page ||
            !page.Bands.Contains(child) || target is < 0 or > ReportBand.MaximumCompletionRows || child.CompleteToNRows == target) return;
        if (target > 0 && page.Bands.Count(item => item.Kind == ReportBandKind.Data &&
            string.Equals(child.ParentBandName, item.Name, StringComparison.OrdinalIgnoreCase)) != 1)
        {
            SetError("补行子带必须直接关联一个数据带，请先设置所属报表带。");
            return;
        }
        CaptureEditSnapshot();
        child.CompleteToNRows = target;
        if (target > 0) child.PrintIfDataBandEmpty = false;
        MarkChanged();
    }

    /// <summary>在当前数据源作用域内同步层级列的改名，保留其他路径。</summary>
    /// <param name="column">原始层级引用。</param>
    /// <param name="source">所属数据源的内部名。</param>
    /// <param name="oldName">改名前的列名。</param>
    /// <param name="newName">新的列名。</param>
    /// <returns>更新后的限定字段或原引用。</returns>
    private static string? RenameHierarchyField(string? column, string source, string oldName, string newName) =>
        string.Equals(ReportBandExpressionReferences.GetGroupFieldPath(column, source), oldName, StringComparison.OrdinalIgnoreCase)
            ? $"{source}.{newName}" : column;

    /// <summary>同步带有表名前缀的层级字段，不改变未限定表名的内部路径。</summary>
    /// <param name="column">原始层级引用。</param>
    /// <param name="oldName">旧表名。</param>
    /// <param name="newName">新表名。</param>
    /// <returns>替换表名前缀后的字段或原引用。</returns>
    private static string? RenameHierarchySource(string? column, string oldName, string newName) =>
        column is not null && column.StartsWith(oldName + ".", StringComparison.OrdinalIgnoreCase)
            ? newName + column[oldName.Length..] : column;
}
