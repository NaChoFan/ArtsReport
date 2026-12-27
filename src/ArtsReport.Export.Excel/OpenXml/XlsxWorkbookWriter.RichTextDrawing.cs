using System.Xml.Linq;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel;

internal static partial class XlsxWorkbookWriter
{
    /// <summary>只将明确转换的RTF送入富文本框，纯文本降级或HTML不在本策略内。</summary>
    private static bool IsDrawingRichText(LayoutComponent component) => component.Content is RichTextLayoutContent { IsRtf: true, ConvertRichText: true };

    /// <summary>布局快照优先，毫米行距转换为DrawingML磅百分位；无快照仅逻辑分行，交由Office折行，不伪称已测量。</summary>
    private static IEnumerable<XElement> CreateRichTextParagraphs(XNamespace a, LayoutComponent component, RichTextLayoutContent content)
    {
        var rows = content.MeasuredLines ?? RichTextVisualLineBuilder.Build(content, double.PositiveInfinity,
            // 禁止折行时只需要共用分行/样式切片；中性度量不会作为字体尺寸写出。
            _ => new() { Width = 0, Height = 1 }).Select(line => new RichTextMeasuredLine { Runs = line.Runs.ToList() }).ToList();
        if (rows.Count == 0) { yield return new XElement(a + "p"); yield break; }
        foreach (var row in rows)
        {
            if (content.MeasuredLines is not null && (!double.IsFinite(row.Height) || row.Height <= 0))
                throw new ReportRenderingException("XLSX富文本快照行高必须为正有限值。");
            if (content.MeasuredLines is not null && row.Runs.Any(run => run.Text.IndexOfAny(['\r', '\n']) >= 0))
                throw new ReportRenderingException("XLSX富文本快照的视觉行不能包含嵌入换行。");
            double height = content.MeasuredLines is not null ? row.Height * 72 / 25.4
                : row.Runs.Select(run => run.FontSize ?? component.FontSize ?? 11).DefaultIfEmpty(11).Max() * 1.2;
            double spacing = Math.Round(height * 100);
            if (!double.IsFinite(spacing) || spacing < 1 || spacing > 20116800)
                throw new ReportRenderingException("XLSX富文本行距超出DrawingML范围。");
            XElement paragraph = new(a + "p", new XElement(a + "pPr",
                new XElement(a + "lnSpc", new XElement(a + "spcPts", new XAttribute("val", spacing))),
                new XElement(a + "spcBef", new XElement(a + "spcPts", new XAttribute("val", 0))),
                new XElement(a + "spcAft", new XElement(a + "spcPts", new XAttribute("val", 0)))));
            foreach (var run in row.Runs.Count > 0 ? row.Runs : [new RichTextLayoutRun()])
                paragraph.Add(CreateRichDrawingRun(a, component, run));
            yield return paragraph;
        }
    }

    /// <summary>使用原生Run样式与a:highlight保留RGB底色，不把字符底色误写为整框填充；文字安全写为节点。</summary>
    private static XElement CreateRichDrawingRun(XNamespace a, LayoutComponent component, RichTextLayoutRun run)
    {
        double size = run.FontSize ?? component.FontSize ?? 11;
        if (!double.IsFinite(size) || size < 1 || size > 4000)
            throw new ReportRenderingException("XLSX富文本文字字号必须在1至4000磅之间。");
        string family = run.FontFamily ?? component.FontFamily ?? "Calibri";
        XElement properties = new(a + "rPr", new XAttribute("sz", Math.Round(size * 100)),
            new XAttribute("b", run.Bold || component.Bold == true ? 1 : 0), new XAttribute("i", run.Italic || component.Italic == true ? 1 : 0),
            new XAttribute("u", run.Underline ? "sng" : "none"), CreateDrawingFill(a, run.Foreground ?? component.Foreground ?? "#000000"));
        if (run.Background is { } background)
        {
            if (background.Length != 7 || background[0] != '#' || !background[1..].All(Uri.IsHexDigit))
                throw new ReportRenderingException("XLSX富文本字符底色必须为六位十六进制RGB颜色。");
            properties.Add(new XElement(a + "highlight", new XElement(a + "srgbClr", new XAttribute("val", background[1..].ToUpperInvariant()))));
        }
        properties.Add(new XElement(a + "latin", new XAttribute("typeface", family)),
            new XElement(a + "ea", new XAttribute("typeface", family)), new XElement(a + "cs", new XAttribute("typeface", family)));
        return new(a + "r", properties, new XElement(a + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), run.Text));
    }
}
