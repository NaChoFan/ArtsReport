namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>表示一次两侧等间距吸附结果。</summary>
/// <param name="Offset">移动对象应施加的轴向修正量。</param>
/// <param name="LeadingEnd">前一个对象的轴向终点。</param>
/// <param name="TrailingStart">后一个对象的轴向起点。</param>
/// <param name="Gap">移动对象两侧的相等间距。</param>
public readonly record struct DesignerEqualGapSnap(double Offset, double LeadingEnd, double TrailingStart, double Gap);
