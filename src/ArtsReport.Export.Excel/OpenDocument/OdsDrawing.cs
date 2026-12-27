using System.Xml.Linq;
using ArtsReport.Layout;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>保存按源顺序物化的原生图层及完整组件占用范围，统一处理图片、条码、形状和后置原生格关系。</summary>
/// <param name="Bounds">组件完整毫米范围，包含图片留白等不能提升后置文字的保守区域。</param>
/// <param name="Element">本次工作簿内部生成的原生形状，不接受外部XML。</param>
internal sealed record OdsDrawing(LayoutRectangle Bounds, XElement Element)
{
    /// <summary>只将正面积相交识别为覆盖，相邻边界不算重叠。</summary>
    /// <param name="other">后置原生格的毫米范围。</param>
    /// <returns>是否需要尚未完成的前景文字绘图。</returns>
    internal bool Overlaps(LayoutRectangle other) => Bounds.Left < other.Right && other.Left < Bounds.Right && Bounds.Top < other.Bottom && other.Top < Bounds.Bottom;
}
