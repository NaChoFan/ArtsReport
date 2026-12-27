using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>只投影已经完成布局的文字；不调用模板事件/格式化器，原值元数据使用明确的产品扩展。</summary>
    internal static XElement CreatePreparedTextElement(LayoutComponent component, LayoutRectangle band)
    {
        if (component.ComponentKind != nameof(TextObject) || component.Content is not TextLayoutContent { IsCellular: false } text || text.Cells.Count != 0)
            throw new InvalidDataException("FPX组件尚未支持写出：" + component.ComponentKind);
        TextObject appearance = new() { FontFamily = component.FontFamily, FontSize = component.FontSize, Bold = component.Bold, Italic = component.Italic };
        double fontSize = component.FontSize ?? 10;
        double pixels = text.FixedLineHeight > 0 ? LayoutUnitConverter.MillimetersToPixels(text.FixedLineHeight) : ReportUnitConverter.PointsToPixels(fontSize) * text.LineHeight;
        XElement result = new("TextObject", new XAttribute("Name", component.SourceName),
            FpxPreparedLayoutWriter.A("Left", (component.Bounds.Left - band.Left) * 3.78), FpxPreparedLayoutWriter.A("Top", (component.Bounds.Top - band.Top) * 3.78),
            FpxPreparedLayoutWriter.A("Width", component.Bounds.Width * 3.78), FpxPreparedLayoutWriter.A("Height", component.Bounds.Height * 3.78),
            new XAttribute("Text", text.Text), new XAttribute("Font", FormatComponentFont(appearance)!),
            new XAttribute("Visible", component.IsVisible), new XAttribute("AllowExpressions", false),
            new XAttribute("CanBreak", component.CanBreak), new XAttribute("GrowToBottom", component.GrowToBottom),
            new XAttribute("HorzAlign", text.HorizontalAlignment), new XAttribute("VertAlign", text.VerticalAlignment), new XAttribute("WordWrap", text.WordWrap),
            FpxPreparedLayoutWriter.A("Angle", text.Angle), new XAttribute("Trimming", text.Trimming), FpxPreparedLayoutWriter.A("LineHeight", pixels),
            new XAttribute("TextFill", component.Foreground ?? "#000000"), new XAttribute("Fill", component.Background ?? "Transparent"),
            new XAttribute("Border.Lines", component.BorderLines), new XAttribute("Border.Color", component.BorderColor), FpxPreparedLayoutWriter.A("Border.Width", component.BorderWidth));
        ReportPadding padding = text.Padding ?? new() { Left = PreparedMillimeters(2), Right = PreparedMillimeters(2) };
        result.SetAttributeValue("Padding", string.Join(",", new[] { padding.Left, padding.Top, padding.Right, padding.Bottom }.Select(value =>
            FpxPreparedLayoutWriter.A("Padding", value * 3.78).Value)));
        FpxSnapshotMetadata.Write(result, component, text);
        return result;
    }
}
