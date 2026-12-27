using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>记录表格列分隔线拖动前两侧的列宽。</summary>
/// <param name="Table">正在编辑的表格。</param>
/// <param name="LeftColumnIndex">分隔线左侧的列索引。</param>
/// <param name="StartClientX">按下时相对视口的横坐标，单位为像素。</param>
/// <param name="StartLeftWidth">左列初始宽度，单位为毫米。</param>
/// <param name="StartRightWidth">右列初始宽度，单位为毫米。</param>
internal sealed record TableColumnResizeOperation(
    TableObject Table,
    int LeftColumnIndex,
    double StartClientX,
    double StartLeftWidth,
    double StartRightWidth);
