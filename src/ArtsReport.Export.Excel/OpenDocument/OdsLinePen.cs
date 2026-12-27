namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>分开保存布局几何与实际写出笔画，防止样式量化的误差累积到虚线周期。</summary>
/// <param name="Style">本工作簿登记的无填色图形样式。</param>
/// <param name="GeometryWidth">模型磅线宽换算的毫米宽，用于虚线节奏和线帽相对尺寸。</param>
/// <param name="InkWidth">按XML六位磅量化后换算的实际毫米笔画，供墨迹占用使用。</param>
/// <param name="IsVisible">alpha非零时须计入向外墨迹；透明节点仍写出。</param>
internal sealed record OdsLinePen(string Style, double GeometryWidth, double InkWidth, bool IsVisible);
