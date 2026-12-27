using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>复核共用fx打开时的选择快照及真实树归属；相同值/ID/源名不代表同一个编辑目标，不执行取数。</summary>
    internal bool CanApplyExpressionDraft(ReportDocument owner,
        (ReportPage? Page, ReportBand? Band, ReportComponent? Component, TableCell? Cell) selection)
    {
        var (page, band, component, cell) = selection;
        if (!ReferenceEquals(owner, Report) || !ReferenceEquals(page, SelectedPage) || !ReferenceEquals(band, SelectedBand)
            || !ReferenceEquals(component, SelectedComponent) || !ReferenceEquals(cell, SelectedTableCell)) return false;
        if (page is not null && !Report.Pages.Any(item => ReferenceEquals(item, page))) return false;
        if (band is not null && (page is null || !page.Bands.Any(item => ReferenceEquals(item, band)))) return false;
        // 复用原组件/源格身份检查；额外核对原Band，防止对象移到另一带后仍借旧行上下文。
        return component is null || band is not null && ContainsComponent(band.Components, component)
            && CanApplyConditionDraft(owner, component, cell);
    }
}
