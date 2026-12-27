namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>表示表格预览中可拖动的列分隔线。</summary>
/// <param name="LeftColumnIndex">分隔线左侧的列索引。</param>
/// <param name="PositionPercentage">分隔线在表格宽度内的百分比位置。</param>
internal sealed record TableColumnBoundary(int LeftColumnIndex, double PositionPercentage);
