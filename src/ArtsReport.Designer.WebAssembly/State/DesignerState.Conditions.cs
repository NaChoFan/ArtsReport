using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>只允许当前报告/选中矩阵的真实正文角色继续编辑；替换外观、移位或已删角色不能借同值草稿。</summary>
    internal bool CanApplyMatrixConditionDraft(ReportDocument owner, DesignerMatrixConditionContext context)
        => CanApplyConditionDraft(owner, context.Matrix) && EnumerateMatrixAppearanceRoles(context.Matrix)
            .Any(role => role.IsBodyRole && role.Property == context.Property && ReferenceEquals(role.Cell, context.Cell) && ReferenceEquals(role.Row, context.Row));

    /// <summary>复核异步条件草稿所属报告、实际选中组件与可选源格；外部移除但仍残留的选择也不能借用。</summary>
    internal bool CanApplyConditionDraft(ReportDocument owner, ReportComponent component, TableCell? cell = null)
        => ReferenceEquals(Report, owner) && ReferenceEquals(SelectedComponent, component) && ContainsRuntimeComponent(Report, component)
            && (cell is null || component is TableObject table && ReferenceEquals(SelectedTableCell, cell)
                && table.Rows.Any(row => row.Cells.Any(item => ReferenceEquals(item, cell))));

    /// <summary>设置当前文本原生数值显示，启用时替换日期/自定义策略；合法副本进入单次撤销，不更改Excel代码。</summary>
    /// <param name="text">目标文本组件。</param>
    /// <param name="format">合法原生配置；空表示清除。</param>
    public void SetTextNumberFormat(TextObject text, ReportNumberFormat? format)
    {
        if (format?.GetValidationError() is string error) throw new ArgumentException(error, nameof(format));
        CaptureEditSnapshot();
        text.NumberFormat = CloneNumberFormat(format);
        if (format is not null) text.ValueFormat = null;
        MarkChanged();
    }
    /// <summary>设置当前文本日期/时间/自定义显示，启用时替换数值策略；清除保留其他属性和Excel码。</summary>
    /// <param name="text">目标文本组件。</param>
    /// <param name="format">合法原生值配置；空仅清除该策略。</param>
    public void SetTextValueFormat(TextObject text, ReportValueFormat? format)
    {
        if (format?.GetValidationError() is string error) throw new ArgumentException(error, nameof(format));
        CaptureEditSnapshot();
        text.ValueFormat = CloneValueFormat(format);
        if (format is not null) text.NumberFormat = null;
        MarkChanged();
    }

    /// <summary>用独立规则副本替换当前组件条件，校验在快照前完成，不改变其他属性或基准样式。</summary>
    /// <param name="component">目标组件，只修改该对象，不隐式批量覆盖其他选择。</param>
    /// <param name="formats">有序条件列表，空表示清除。</param>
    public void SetComponentConditions(ReportComponent component, List<ReportConditionalFormat> formats)
    {
        foreach (var format in formats)
            if (format.GetValidationError() is string error) throw new ArgumentException(error, nameof(formats));
        CaptureEditSnapshot();
        component.ConditionalFormats = formats.Select(CloneConditionalFormat).ToList();
        MarkChanged();
    }
    /// <summary>复制完整条件样式，不与源规则共享可变实例。</summary>
    internal static ReportConditionalFormat CloneConditionalFormat(ReportConditionalFormat format) => new()
    {
        Condition = format.Condition, Foreground = format.Foreground, Background = format.Background,
        FontFamily = format.FontFamily, FontSize = format.FontSize, Bold = format.Bold, Italic = format.Italic,
        BorderLines = format.BorderLines, BorderColor = format.BorderColor, BorderWidth = format.BorderWidth, Visible = format.Visible,
    };

    /// <summary>替换选中单元格的有序条件，每格独立副本，批量修改只捕获一次快照。</summary>
    /// <param name="formats">合法单元格条件；空列表表示全部清除。</param>
    public void SetSelectedTableCellConditions(List<ReportConditionalFormat> formats)
    {
        foreach (var format in formats)
            if (format.GetValidationError(false) is string error) throw new ArgumentException(error, nameof(formats));
        UpdateSelectedTableCells(cell => cell.ConditionalFormats = formats.Select(CloneConditionalFormat).ToList());
    }
    /// <summary>修改组件名称并维护Matrix自身条件中的位置引用；改名与引用替换共用一次撤销快照。</summary>
    /// <param name="component">要修改的组件。</param>
    /// <param name="name">新的组件名称。</param>
    public void UpdateComponentName(ReportComponent component, string name)
    {
        if (component.Name == name) return;
        CaptureEditSnapshot();
        RenameMatrixConditionReferences(component, component.Name, name);
        component.Name = name;
        MarkChanged();
    }

    /// <summary>枚举Matrix全部角色原型，包括当前未启用的总计，避免再次启用时留下旧引用。</summary>
    private static IEnumerable<TableCell> EnumerateMatrixAppearanceCells(MatrixObject matrix)
        => EnumerateMatrixAppearanceRoles(matrix).Select(item => item.Cell);

    /// <summary>角色元数据供改名维护与条件引用预检共用，路径保留物理下标；正文聚合角色不代表该次布局一定输出。</summary>
    private static IEnumerable<(TableCell Cell, string Property, bool IsBodyRole, MatrixRowAppearance Row)> EnumerateMatrixAppearanceRoles(MatrixObject matrix)
    {
        if (matrix.Appearance is not { } appearance) yield break;
        var rows = appearance.Headers.Select((row, index) => (Row: row, Path: $"Appearance/Headers/{index + 1}", Body: false))
            .Append((appearance.Detail, "Appearance/Detail", true))
            .Concat(appearance.Subtotals.Select((row, index) => (row, $"Appearance/Subtotals/{index + 1}", true)));
        if (appearance.Total is { } total) rows = rows.Append((total, "Appearance/Total", true));
        foreach (var (row, path, body) in rows)
        {
            for (int index = 0; index < row.RowHeaders.Count; index++) yield return (row.RowHeaders[index], $"{path}/RowHeaders/{index + 1}", false, row);
            yield return (row.Detail, path + "/Detail", body, row);
            for (int index = 0; index < row.Subtotals.Count; index++) yield return (row.Subtotals[index], $"{path}/Subtotals/{index + 1}", body, row);
            if (row.Total is { } cellTotal) yield return (cellTotal, path + "/Total", body, row);
        }
    }

    /// <summary>只维护当前对象的三个已支持标量变量，跳过引号文字、字段括号及同名前缀；不改写任意C#脚本。</summary>
    private static void RenameMatrixConditionReferences(ReportComponent component, string oldName, string newName)
    {
        if (component is not MatrixObject matrix || string.IsNullOrEmpty(oldName)) return;
        string pattern = "\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*'|\\[[^\\]]*\\]|(?<![\\w.])"
            + Regex.Escape(oldName) + "\\.(?:RowIndex|ColumnIndex|AggregateValue)\\b";
        foreach (ReportConditionalFormat format in matrix.ConditionalFormats.Concat(
            EnumerateMatrixAppearanceCells(matrix).SelectMany(cell => cell.ConditionalFormats)))
        {
            format.Condition = Regex.Replace(format.Condition, pattern, match =>
                match.Value.StartsWith('"') || match.Value.StartsWith('\'') || match.Value.StartsWith('[')
                    ? match.Value : newName + match.Value[oldName.Length..],
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }
}
