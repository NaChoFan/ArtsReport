using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>记录从标尺新建或移动已有参考线的起点与预览位置。</summary>
/// <param name="orientation">参考线方向。</param>
/// <param name="existingIndex">原参考线索引，新建时为空。</param>
/// <param name="startClientX">按下时相对视口的横坐标，单位为像素。</param>
/// <param name="startClientY">按下时相对视口的纵坐标，单位为像素。</param>
/// <param name="startPosition">按下时的页面坐标，单位为毫米。</param>
/// <param name="currentPosition">首次预览的参考线位置，单位为毫米。</param>
internal sealed class GuideDragOperation(DesignerGuideOrientation orientation, int? existingIndex,
    double startClientX, double startClientY, double startPosition, double currentPosition)
{
    /// <summary>参考线方向。</summary>
    internal DesignerGuideOrientation Orientation { get; } = orientation;

    /// <summary>原有参考线索引。</summary>
    internal int? ExistingIndex { get; } = existingIndex;

    /// <summary>初始指针横坐标。</summary>
    internal double StartClientX { get; } = startClientX;

    /// <summary>初始指针纵坐标。</summary>
    internal double StartClientY { get; } = startClientY;

    /// <summary>参考线初始位置。</summary>
    internal double StartPosition { get; } = startPosition;

    /// <summary>当前参考线的页面坐标。</summary>
    internal double CurrentPosition { get; set; } = currentPosition;
}
