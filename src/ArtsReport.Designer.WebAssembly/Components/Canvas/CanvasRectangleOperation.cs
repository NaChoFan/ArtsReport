using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>统一保存框选和工具箱拖绘时的视口起点与局部矩形，坐标均为像素。</summary>
/// <param name="band">操作所在的报表带。</param>
/// <param name="ownerContainer">直接父容器，顶层操作时为空。</param>
/// <param name="startClientX">按下时相对视口的横坐标。</param>
/// <param name="startClientY">按下时相对视口的纵坐标。</param>
/// <param name="startOffsetX">按下时的局部横坐标。</param>
/// <param name="startOffsetY">按下时的局部纵坐标。</param>
/// <param name="extendSelection">框选保留原有选择时为真。</param>
internal sealed class CanvasRectangleOperation(ReportBand band, ContainerObject? ownerContainer,
    double startClientX, double startClientY, double startOffsetX, double startOffsetY, bool extendSelection = false)
{
    /// <summary>操作所在的报表带。</summary>
    internal ReportBand Band { get; } = band;

    /// <summary>局部坐标所属的容器。</summary>
    internal ContainerObject? OwnerContainer { get; } = ownerContainer;

    /// <summary>初始局部横坐标。</summary>
    internal double StartOffsetX { get; } = startOffsetX;

    /// <summary>初始局部纵坐标。</summary>
    internal double StartOffsetY { get; } = startOffsetY;

    /// <summary>当前局部横坐标。</summary>
    internal double CurrentOffsetX { get; private set; } = startOffsetX;

    /// <summary>当前局部纵坐标。</summary>
    internal double CurrentOffsetY { get; private set; } = startOffsetY;

    /// <summary>是否保留框选前的选择。</summary>
    internal bool ExtendSelection { get; } = extendSelection;

    /// <summary>根据指针与自动滚动的累计位移更新矩形终点。</summary>
    /// <param name="clientX">当前视口横坐标。</param>
    /// <param name="clientY">当前视口纵坐标。</param>
    /// <param name="scrollLeft">累计水平滚动量。</param>
    /// <param name="scrollTop">累计垂直滚动量。</param>
    internal void Update(double clientX, double clientY, double scrollLeft, double scrollTop)
    {
        CurrentOffsetX = StartOffsetX + clientX - startClientX + scrollLeft;
        CurrentOffsetY = StartOffsetY + clientY - startClientY + scrollTop;
    }
}
