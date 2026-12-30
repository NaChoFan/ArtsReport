using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>保存一次撤销节点中的报表 JSON 与稳定对象标识，避免恢复后选择上下文丢失。</summary>
internal sealed record DesignerEditSnapshot(
    byte[] ReportJson,
    string? SelectedPageId,
    string? SelectedBandId,
    IReadOnlyList<string> SelectedComponentIds,
    IReadOnlyList<ReportImportDiagnostic> ImportDiagnostics,
    bool RequiresPreviewData,
    bool OpenedFrx,
    ArtsReport.Compatibility.FastReport.FrxReportTemplateSerializer.EditSource? FrxSource,
    (int Active, int Anchor, int Child)? CellRange);
