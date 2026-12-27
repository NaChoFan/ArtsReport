using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>以按下时的带高为基准预览，并在首次有效移动时记录一次撤销。</summary>
/// <param name="band">当前报表带。</param>
/// <param name="startClientY">按下时相对视口的纵坐标，单位为像素。</param>
/// <param name="startHeight">初始带高，单位为毫米。</param>
internal sealed class BandResizeOperation(ReportBand band, double startClientY, double startHeight)
{
    /// <summary>正在调整的报表带。</summary>
    internal ReportBand Band { get; } = band;

    /// <summary>初始指针纵坐标。</summary>
    internal double StartClientY { get; } = startClientY;

    /// <summary>按下时的带高。</summary>
    internal double StartHeight { get; } = startHeight;

    /// <summary>已保存本次调整的撤销快照时为真。</summary>
    internal bool SnapshotCaptured { get; set; }
}
