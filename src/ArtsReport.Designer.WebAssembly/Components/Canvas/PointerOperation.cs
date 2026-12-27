using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>记录一次移动或缩放的起点和原始外框，保证每帧相对按下时的位置计算。</summary>
/// <param name="Component">当前操作的组件。</param>
/// <param name="Band">操作所在的报表带。</param>
/// <param name="OwnerContainer">直接父容器，顶层组件为空。</param>
/// <param name="Kind">移动或缩放。</param>
/// <param name="Handle">缩放控制点。</param>
/// <param name="StartClientX">按下时相对视口的横坐标，单位为像素。</param>
/// <param name="StartClientY">按下时相对视口的纵坐标，单位为像素。</param>
/// <param name="StartLeft">组件初始横坐标，单位为毫米。</param>
/// <param name="StartTop">组件初始纵坐标，单位为毫米。</param>
/// <param name="StartWidth">组件初始宽度，单位为毫米。</param>
/// <param name="StartHeight">组件初始高度，单位为毫米。</param>
/// <param name="GroupLeft">多选外框左侧坐标，单位为毫米。</param>
/// <param name="GroupTop">多选外框顶部坐标，单位为毫米。</param>
/// <param name="GroupWidth">多选外框宽度，单位为毫米。</param>
/// <param name="GroupHeight">多选外框高度，单位为毫米。</param>
/// <param name="GroupCount">参加本次拖动的组件数。</param>
internal sealed record PointerOperation(
    ReportComponent Component,
    ReportBand Band,
    ContainerObject? OwnerContainer,
    PointerOperationKind Kind,
    ComponentResizeHandle Handle,
    double StartClientX,
    double StartClientY,
    double StartLeft,
    double StartTop,
    double StartWidth,
    double StartHeight,
    double GroupLeft,
    double GroupTop,
    double GroupWidth,
    double GroupHeight,
    int GroupCount);
