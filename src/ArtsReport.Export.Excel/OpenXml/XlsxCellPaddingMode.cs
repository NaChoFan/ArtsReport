namespace ArtsReport.Export.Excel;

/// <summary>表示XLSX显式单格留白的输出策略，区分原生单元格限制与快照绘图模式。</summary>
public enum XlsxCellPaddingMode
{
    /// <summary>拒绝显式留白，避免在未授权快照语义时默默改变导出；默认策略。</summary>
    Reject,
    /// <summary>保留原单元格类型、数值和格式，并叠加带留白的可编辑文本框快照；编辑底层值不会自动更新快照。</summary>
    DrawingOverlay,
}
