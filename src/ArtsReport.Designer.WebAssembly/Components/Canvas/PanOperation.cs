namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>记录平移画布时上一次收到的指针位置。</summary>
/// <param name="ClientX">相对视口的横坐标，单位为像素。</param>
/// <param name="ClientY">相对视口的纵坐标，单位为像素。</param>
internal sealed record PanOperation(double ClientX, double ClientY);
