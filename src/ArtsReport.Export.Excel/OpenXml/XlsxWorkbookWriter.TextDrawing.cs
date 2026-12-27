using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel;

internal static partial class XlsxWorkbookWriter
{
    /// <summary>共用原生文本框输出：普通重叠文字仅绘图，留白快照另保留底层数据并以不透明图层防止双重显示。</summary>
    private static void WriteTextAnchor(XmlWriter writer, WorksheetShape shape, int objectId)
    {
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        LayoutComponent component = shape.TextComponent!;
        var rich = component.Content as RichTextLayoutContent;
        TextLayoutContent text = component.Content as TextLayoutContent ?? new() { WordWrap = rich?.MeasuredLines is null };
        var padding = ReportPaddingGeometry.Copy(text.Padding);
        XElement transform = new(a + "xfrm",
            new XElement(a + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
            new XElement(a + "ext", new XAttribute("cx", ToEnglishMetricUnits(shape.Width)), new XAttribute("cy", ToEnglishMetricUnits(shape.Height))));
        if (double.IsFinite(text.Angle) && text.Angle != 0)
            transform.SetAttributeValue("rot", Math.Round(text.Angle % 360 * 60000));
        XElement body = new(xdr + "txBody",
            new XElement(a + "bodyPr", new XAttribute("wrap", text.WordWrap ? "square" : "none"),
                new XAttribute("anchor", text.VerticalAlignment switch { TextVerticalAlignment.Center => "ctr", TextVerticalAlignment.Bottom => "b", _ => "t" }),
                new XAttribute("lIns", PaddingInset(padding?.Left ?? 0)), new XAttribute("rIns", PaddingInset(padding?.Right ?? 0)),
                new XAttribute("tIns", PaddingInset(padding?.Top ?? 0)), new XAttribute("bIns", PaddingInset(padding?.Bottom ?? 0)),
                new XAttribute("vertOverflow", "clip"), new XAttribute("horzOverflow", "clip"),
                new XElement(a + "noAutofit")),
            new XElement(a + "lstStyle"));
        if (rich is not null) body.Add(CreateRichTextParagraphs(a, component, rich));
        else foreach (string line in text.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            body.Add(CreateTextParagraph(a, component, text, line));
        XElement stroke = new(a + "ln");
        if (component.BorderLines == ReportBorderLines.None) stroke.Add(new XElement(a + "noFill"));
        else
        {
            stroke.SetAttributeValue("w", DrawingMlTextBoxGeometry.GetBorderWidth(component.BorderWidth));
            stroke.Add(CreateDrawingFill(a, component.BorderColor));
        }
        new XElement(xdr + "oneCellAnchor",
            new XElement(xdr + "from", new XElement(xdr + "col", shape.Column - 1), new XElement(xdr + "colOff", 0),
                new XElement(xdr + "row", shape.Row - 1), new XElement(xdr + "rowOff", 0)),
            new XElement(xdr + "ext", new XAttribute("cx", ToEnglishMetricUnits(shape.Width)), new XAttribute("cy", ToEnglishMetricUnits(shape.Height))),
            new XElement(xdr + "sp", new XAttribute("macro", string.Empty),
                new XElement(xdr + "nvSpPr", new XElement(xdr + "cNvPr", new XAttribute("id", objectId), new XAttribute("name", $"{(rich is null ? "文本" : "富文本")} {objectId}"),
                    rich is not null ? new XAttribute("descr", "RTF可编辑富文本框；对应文字不存入原生单元格，字体与高亮外观由Office查看器绘制。") : null,
                    shape.SnapshotCellReference is { } reference ? new XAttribute("descr", $"留白显示快照；原数据在本页{reference}，编辑原值不会自动刷新此文本框。") : null),
                    new XElement(xdr + "cNvSpPr", new XAttribute("txBox", 1))),
                new XElement(xdr + "spPr", transform,
                    DrawingMlTextBoxGeometry.Create(component.BorderLines),
                    CreateDrawingFill(a, component.Background), stroke), body),
            new XElement(xdr + "clientData")).WriteTo(writer);
    }

    /// <summary>DrawingML内边距使用有符号32位EMU；超范围必须失败，不能溢出成负值。</summary>
    private static long PaddingInset(double millimeters)
    {
        if (millimeters > int.MaxValue / 36000d) throw new ReportRenderingException("XLSX文本框留白超出DrawingML可表示的EMU范围。");
        return ToEnglishMetricUnits(millimeters);
    }

    /// <summary>保留段落、空白和基础字符样式；文本以 XML 文本节点写入，不解释为公式或标记。</summary>
    private static XElement CreateTextParagraph(XNamespace a, LayoutComponent component, TextLayoutContent text, string line)
    {
        double size = component.FontSize is > 0 and <= 4000 ? component.FontSize.Value : 11;
        string family = string.IsNullOrWhiteSpace(component.FontFamily) ? "Calibri" : component.FontFamily;
        // 共享布局用字号乘行高倍率得到固定行距；不要让 Office 按替代字体度量再次推断。
        double lineSpacing = Math.Round((text.FixedLineHeight > 0 ? LayoutUnitConverter.MillimetersToPoints(text.FixedLineHeight)
            : size * (text.LineHeight > 0 ? text.LineHeight : 1.2)) * 100);
        if (!double.IsFinite(lineSpacing) || lineSpacing > 20116800)
            throw new InvalidOperationException("XLSX 文本行距超过 DrawingML 支持范围。");
        return new(a + "p",
            new XElement(a + "pPr", new XAttribute("algn", text.HorizontalAlignment switch
            { TextHorizontalAlignment.Center => "ctr", TextHorizontalAlignment.Right => "r", _ => "l" }),
                new XElement(a + "lnSpc", new XElement(a + "spcPts", new XAttribute("val", lineSpacing))),
                new XElement(a + "spcBef", new XElement(a + "spcPts", new XAttribute("val", 0))),
                new XElement(a + "spcAft", new XElement(a + "spcPts", new XAttribute("val", 0)))),
            new XElement(a + "r",
                new XElement(a + "rPr", new XAttribute("sz", Math.Round(size * 100).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("b", component.Bold ? 1 : 0), new XAttribute("i", component.Italic ? 1 : 0),
                    CreateDrawingFill(a, component.Foreground ?? "#000000"),
                    new XElement(a + "latin", new XAttribute("typeface", family)), new XElement(a + "ea", new XAttribute("typeface", family))),
                new XElement(a + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line)));
    }

    /// <summary>空背景表示透明；有效颜色共用工作簿既有 RGB 归一化入口。</summary>
    private static XElement CreateDrawingFill(XNamespace a, string? color) => string.IsNullOrWhiteSpace(color)
        ? new(a + "noFill")
        : new(a + "solidFill", new XElement(a + "srgbClr", new XAttribute("val", NormalizeRgbColor(color))));
}
