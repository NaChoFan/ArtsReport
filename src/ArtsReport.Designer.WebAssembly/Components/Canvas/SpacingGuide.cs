namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>表示两个组件间的一条等间距辅助线。</summary>
/// <param name="IsVertical">间隔沿垂直方向时为真。</param>
/// <param name="Start">间隔起点，单位为毫米。</param>
/// <param name="End">间隔终点，单位为毫米。</param>
/// <param name="Cross">辅助线在另一轴上的位置，单位为毫米。</param>
/// <param name="Gap">相等的间距，单位为毫米。</param>
internal sealed record SpacingGuide(bool IsVertical, double Start, double End, double Cross, double Gap);
