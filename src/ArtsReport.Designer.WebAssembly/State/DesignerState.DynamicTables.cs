using ArtsReport.Core;
using ArtsReport.Layout.Tables.ManualBuild;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>明细格和格内对象的候选字段来自动态表格游标，固定格仍使用所在报表带的上下文。</summary>
    /// <param name="table">当前单元格所属表格。</param>
    /// <returns>明细源名称和供表达式编辑器显示的说明。</returns>
    internal (string? DataSourceName, string Description) GetTableCellExpressionContext(TableObject table)
    {
        if (CanSetWrappedOrder(table) && DynamicTableRules.TryRead(Report, out var plans) && plans.TryGetValue(table.Name, out var plan)
            && plan.Source is { } source)
        {
            if ((plan.ByColumn ? SelectedTableColumnIndex : SelectedTableRowIndex) == (plan.FieldCells is null ? plan.Body : 1))
                return (plan.Detail ?? source, "按动态表格的当前明细记录提供字段，最终结果请查看完整预览。");
            if (plan.Detail is not null) return (source, "当前行使用动态表格的主记录字段。");
        }
        return GetSelectedRowExpressionContext();
    }

    /// <summary>以一次可撤销编辑设置或移除动态构建。提交前校验整份脚本及所有绑定，绝不合并用户脚本。</summary>
    /// <param name="draft">当前表格面板的待提交配置。</param>
    /// <param name="remove">只删除当前表格的构建声明，保留格子、内容及其他表的配置。</param>
    /// <returns>完成有效提交返回真，面板过期、参数非法或脚本冲突返回假。</returns>
    internal bool ApplyDynamicTable(DynamicTableDraft draft, bool remove = false)
    {
        TableObject table = draft.Table;
        if (IsBusy || table != SelectedComponent || table.IsLocked || SelectedBand is not { } band
            || !ContainsRuntimeComponent(Report, table)) return false;
        if (!band.Components.Contains(table) || band.Kind is not (ReportBandKind.Data or ReportBandKind.ReportTitle or ReportBandKind.ReportSummary))
        {
            SetError("请把表格直接放在数据带、报表标题或报表汇总带中。空白报表可选中间的数据带。");
            return false;
        }
        if (!DynamicTableRules.TryRead(Report, out var plans))
        {
            SetError("已有脚本或手写构建事件，向导不能覆盖。请在脚本面板维护原声明。");
            return false;
        }
        TableObject? grid = null;
        if (remove)
        {
            if (!plans.Remove(table.Name)) return false;
        }
        else
        {
            if (!IsGridIdentifier(table.Name) || Report.Pages.SelectMany(page => page.Bands).SelectMany(item => item.Components)
                .OfType<TableObject>().Count(item => item.Name == table.Name) != 1)
            {
                SetError("表格需要唯一名称，请使用字母、下划线和非首位数字。");
                return false;
            }
            string error = draft.Prepare(Report, band, out var plan, out grid);
            if (error.Length != 0) { SetError(error); return false; }
            if (plan.FieldCells is { } cells && (!IsGridIdentifier(cells.Header) || !IsGridIdentifier(cells.Body)))
            {
                SetError("字典模式的单元格名只能使用字母、下划线和非首位数字。");
                return false;
            }
            plans[table.Name] = plan;
        }
        string script = DynamicTableRules.Write(plans);
        var bindings = plans.Keys.Select(name => (Table: name, Handler: DynamicTableRules.Handler(name))).ToArray();
        if (bindings.Length != 0 && ManualTableParser.Parse(script, bindings[0].Table, bindings[0].Handler, bindings) is null)
        {
            SetError("生成规则超出限制。一个报表最多包含 16 张动态表，乘法表需独立使用。请检查配置。");
            return false;
        }

        CaptureEditSnapshot();
        Report.ScriptCode = script;
        SetComponentScriptEventCore(table, "ManualBuild", remove ? "" : DynamicTableRules.Handler(table.Name));
        if (grid is not null)
        {
            table.Columns = grid.Columns;
            table.Rows = grid.Rows;
            table.Width = grid.Columns.Sum(column => column.Width);
            table.Height = grid.Rows.Sum(row => row.Height);
            band.Height = Math.Max(band.Height, table.Top + table.Height);
            table.HeaderColumnCount = grid.HeaderColumnCount;
            table.HeaderRowCount = grid.HeaderRowCount;
            table.RepeatHeader = true;
            table.HorizontalPagination = table.VerticalPagination = true;
            _selectedTableCell = _selectedTableCellAnchor = table.Rows[0].Cells[0];
            _selectedCellObject = null;
        }
        if ((remove || draft.Mode != "Columns") && table.PageOrder == ReportTablePageOrder.Wrapped)
            table.PageOrder = ReportTablePageOrder.AcrossThenDown;
        MarkChanged();
        return true;
    }

    /// <summary>只允许单个未转义标识符，组件名称不能拼接调用、字符串或额外语句。</summary>
    /// <param name="name">表格或单元格的内部名称。</param>
    /// <returns>名称能安全写入构建声明时返回真。</returns>
    private static bool IsGridIdentifier(string name) => name.Length is > 0 and <= 256
        && !char.IsAsciiDigit(name[0]) && name.All(c => c == '_' || char.IsLetter(c) || char.IsAsciiDigit(c));
}
