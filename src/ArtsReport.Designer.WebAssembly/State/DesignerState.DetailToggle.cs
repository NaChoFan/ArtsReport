using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>只列出当前主带直接拥有、且未交由其他复选框控制的同页明细带。</summary>
    /// <param name="check">当前实际选中的复选框，表格内嵌控件不能控制独立数据带。</param>
    /// <returns>用户可选择的明细带及其所在主表的键字段。</returns>
    internal (ReportBand[] Details, string[] Keys) GetDetailToggleChoices(CheckBoxObject check)
    {
        if (SelectedComponent != check || SelectedPage is not { } page || SelectedBand is not { Kind: ReportBandKind.Data } parent ||
            !parent.Components.Contains(check) || parent.DataSourceName is not { } source ||
            Report.FindDataSource(source) is not { Enabled: true }) return ([], []);
        var details = page.Bands.Where(band => band.Kind == ReportBandKind.Data && band != parent &&
            string.Equals(band.ParentBandName, parent.Name, StringComparison.OrdinalIgnoreCase) &&
            !parent.Components.OfType<CheckBoxObject>().Any(other => other != check &&
                string.Equals(band.Name, other.DetailBandName, StringComparison.OrdinalIgnoreCase))).ToArray();
        return (details, GetBandKeyFields(parent));
    }

    /// <summary>将复选框改为按主行键切换指定明细的加减号。一次修改包含全部关联设置，撤销后恢复原有外观与布尔表达式。</summary>
    /// <param name="check">当前主数据带中实际选中的复选框。</param>
    /// <param name="detailBandName">同页直接从带的内部名，留空解除关联。</param>
    /// <param name="field">区分主记录的唯一字段路径，不包含表名前缀或方括号。</param>
    internal void SetDetailToggle(CheckBoxObject check, string? detailBandName, string? field)
    {
        if (IsBusy || check.IsLocked || SelectedComponent != check || SelectedBand?.Components.Contains(check) != true) return;
        var choices = GetDetailToggleChoices(check);
        bool clear = string.IsNullOrWhiteSpace(detailBandName);
        if (!clear && (!choices.Details.Any(item => item.Name == detailBandName) || !choices.Keys.Contains(field))) return;
        if (clear && check.DetailBandName is null || !clear && check.DetailBandName == detailBandName && check.DetailKeyField == field) return;
        CaptureEditSnapshot();
        check.DetailBandName = clear ? null : detailBandName;
        check.DetailKeyField = clear ? null : field;
        if (!clear)
        {
            check.CheckedSymbol = CheckBoxCheckedSymbol.Plus;
            check.UncheckedSymbol = CheckBoxUncheckedSymbol.Minus;
            check.HideIfUnchecked = false;
            check.IsChecked = true;
            if (check.Text == "选项") check.Text = string.Empty;
        }
        MarkChanged();
    }
}
