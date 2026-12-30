using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>向 FRX Dictionary 写入声明式 Total 元素。</summary>
    private static void WriteTotals(XElement dictionary, ReportDocument report)
    {
        foreach (ReportTotal total in report.Totals)
        {
            XElement element = new("Total",
                new XAttribute("Name", total.Name),
                new XAttribute("TotalType", total.TotalType.ToString()));
            AddAttribute(element, "Expression", ToFrxExpression(total.Expression));
            AddAttribute(element, "Evaluator", total.EvaluatorBandName);
            AddAttribute(element, "PrintOn", total.PrintOnBandName);
            if (!total.ResetAfterPrint) element.SetAttributeValue("ResetAfterPrint", false);
            if (total.ResetOnReprint) element.SetAttributeValue("ResetOnReprint", true);
            AddAttribute(element, "EvaluateCondition", ToFrxExpression(total.Condition));
            if (total.IncludeInvisibleRows) element.SetAttributeValue("IncludeInvisibleRows", true);
            dictionary.Add(element);
        }
    }

    /// <summary>从 FRX Dictionary 读取声明式 Total 定义。</summary>
    private static void MapTotals(XElement dictionary, ReportDocument report)
    {
        foreach (XElement totalElement in dictionary.Elements("Total"))
        {
            string? name = GetString(totalElement, "Name");
            if (string.IsNullOrWhiteSpace(name)) continue;

            ReportTotalKind kind = Enum.TryParse(GetString(totalElement, "TotalType"), true, out ReportTotalKind parsed)
                ? parsed
                : ReportTotalKind.Sum;
            report.Totals.Add(new ReportTotal
            {
                Name = name,
                TotalType = kind,
                Expression = NormalizeLocalExpression(totalElement, GetString(totalElement, "Expression")) ?? string.Empty,
                EvaluatorBandName = NormalizeReference(GetString(totalElement, "Evaluator")),
                PrintOnBandName = NormalizeReference(GetString(totalElement, "PrintOn")),
                ResetAfterPrint = GetBool(totalElement, "ResetAfterPrint", true),
                ResetOnReprint = GetBool(totalElement, "ResetOnReprint", false),
                Condition = NormalizeLocalExpression(totalElement, GetString(totalElement, "EvaluateCondition")),
                IncludeInvisibleRows = GetBool(totalElement, "IncludeInvisibleRows", false),
            });
        }
    }

    /// <summary>向 FRX ReportPage 写入水印与高级页面版式属性。</summary>
    private static void WritePageCommercialAttributes(XElement element, ReportPage page)
    {
        if (page.Settings.UnlimitedHeight) element.SetAttributeValue("UnlimitedHeight", true);
        if (page.Settings.UnlimitedWidth) element.SetAttributeValue("UnlimitedWidth", true);
        if (page.Settings.MirrorMargins) element.SetAttributeValue("MirrorMargins", true);
        if (page.Settings.Duplex != PageDuplex.Default) element.SetAttributeValue("Duplex", page.Settings.Duplex.ToString());
        if (!page.TitleBeforeHeader) element.SetAttributeValue("TitleBeforeHeader", false);
        if (page.PrintOnPreviousPage) element.SetAttributeValue("PrintOnPreviousPage", true);
        if (!page.Visible) element.SetAttributeValue("Visible", false);
        AddAttribute(element, "OutlineExpression", ToFrxExpression(page.OutlineExpression));

        if (page.Watermark is { } watermark && (watermark.Enabled || !string.IsNullOrWhiteSpace(watermark.Text) || !string.IsNullOrWhiteSpace(watermark.ImageBase64)))
        {
            element.SetAttributeValue("Watermark.Enabled", watermark.Enabled);
            AddAttribute(element, "Watermark.Text", watermark.Text);
            AddAttribute(element, "Watermark.Font", $"{watermark.FontFamily}, {watermark.FontSize.ToString("R", CultureInfo.InvariantCulture)}pt");
            AddAttribute(element, "Watermark.TextFill.Color", watermark.TextColor);
            element.SetAttributeValue("Watermark.TextRotation", watermark.TextRotation.ToString());
            if (!watermark.ShowTextOnTop) element.SetAttributeValue("Watermark.ShowTextOnTop", false);
            AddAttribute(element, "Watermark.Image", watermark.ImageBase64);
            if (watermark.ImageSize != WatermarkImageSize.Zoom) element.SetAttributeValue("Watermark.ImageSize", watermark.ImageSize.ToString());
            if (watermark.ImageTransparency > 0) element.SetAttributeValue("Watermark.ImageTransparency", FormatNumber(watermark.ImageTransparency));
            if (watermark.ShowImageOnTop) element.SetAttributeValue("Watermark.ShowImageOnTop", true);
        }
    }

    /// <summary>从 FRX ReportPage 读取水印与高级页面版式属性。</summary>
    private static void ReadPageCommercialAttributes(XElement pageElement, ReportPage page)
    {
        page.Settings.UnlimitedHeight = GetBool(pageElement, "UnlimitedHeight", false);
        page.Settings.UnlimitedWidth = GetBool(pageElement, "UnlimitedWidth", false);
        page.Settings.MirrorMargins = GetBool(pageElement, "MirrorMargins", false);
        if (Enum.TryParse(GetString(pageElement, "Duplex"), true, out PageDuplex duplex))
        {
            page.Settings.Duplex = duplex;
        }
        // FRX 缺省先输出报表标题，显式关闭时才把首个页眉置于标题之前。
        page.TitleBeforeHeader = GetBool(pageElement, "TitleBeforeHeader", true);
        page.PrintOnPreviousPage = GetBool(pageElement, "PrintOnPreviousPage", false);
        page.Visible = GetBool(pageElement, "Visible", true);
        page.OutlineExpression = NormalizeLocalExpression(pageElement, GetString(pageElement, "OutlineExpression"));

        bool hasWatermark = pageElement.Attributes().Any(attr => attr.Name.LocalName.StartsWith("Watermark.", StringComparison.Ordinal));
        if (!hasWatermark) return;

        ReportWatermark watermark = new()
        {
            Enabled = GetBool(pageElement, "Watermark.Enabled", false),
            Text = GetString(pageElement, "Watermark.Text") ?? string.Empty,
            TextColor = NormalizeColor(GetString(pageElement, "Watermark.TextFill.Color") ?? GetString(pageElement, "Watermark.TextFill"), "#28808080") ?? "#28808080",
            ShowTextOnTop = GetBool(pageElement, "Watermark.ShowTextOnTop", true),
            ImageBase64 = GetString(pageElement, "Watermark.Image"),
            ImageTransparency = Math.Clamp(GetDouble(pageElement, "Watermark.ImageTransparency", 0), 0, 1),
            ShowImageOnTop = GetBool(pageElement, "Watermark.ShowImageOnTop", false),
        };
        string? wmFont = GetString(pageElement, "Watermark.Font");
        if (!string.IsNullOrWhiteSpace(wmFont))
        {
            watermark.FontFamily = wmFont.Split(',').FirstOrDefault()?.Trim() ?? watermark.FontFamily;
            watermark.FontSize = ParseFontSize(wmFont, 60);
        }
        if (Enum.TryParse(GetString(pageElement, "Watermark.TextRotation"), true, out WatermarkTextRotation rotation))
        {
            watermark.TextRotation = rotation;
        }
        if (Enum.TryParse(GetString(pageElement, "Watermark.ImageSize"), true, out WatermarkImageSize imageSize))
        {
            watermark.ImageSize = imageSize;
        }

        page.Watermark = watermark;
    }

    /// <summary>向 FRX 组件元素写入超链接、书签、大纲与输出可见性属性。</summary>
    private static void WriteComponentCommercialAttributes(XElement element, ReportComponent component)
    {
        if (!component.Printable) element.SetAttributeValue("Printable", false);
        if (!component.Exportable) element.SetAttributeValue("Exportable", false);
        AddAttribute(element, "VisibleExpression", component.VisibleExpression);
        AddAttribute(element, "PrintableExpression", component.PrintableExpression);
        AddAttribute(element, "ExportableExpression", component.ExportableExpression);
        AddAttribute(element, "Bookmark", component.Bookmark);
        AddAttribute(element, "OutlineExpression", ToFrxExpression(component.OutlineExpression));

        if (component.Hyperlink is { Kind: not ReportHyperlinkKind.None } hyperlink)
        {
            element.SetAttributeValue("Hyperlink.Kind", hyperlink.Kind.ToString());
            AddAttribute(element, "Hyperlink.Value", hyperlink.Value);
            AddAttribute(element, "Hyperlink.Expression", ToFrxExpression(hyperlink.Expression));
            AddAttribute(element, hyperlink.Kind == ReportHyperlinkKind.DetailPage
                ? "Hyperlink.DetailPageName" : "Hyperlink.DetailReportName", hyperlink.DetailTarget);
            AddAttribute(element, "Hyperlink.ReportParameter", hyperlink.DetailParameterName);
            if (hyperlink.OpenLinkInNewTab) element.SetAttributeValue("Hyperlink.OpenLinkInNewTab", true);
        }
    }

    /// <summary>从 FRX 组件元素读取超链接、书签、大纲与输出可见性属性。</summary>
    private static void ReadComponentCommercialAttributes(ReportComponent component, XElement element)
    {
        component.Printable = GetBool(element, "Printable", true);
        component.Exportable = GetBool(element, "Exportable", true);
        component.VisibleExpression = NormalizeExpression(GetString(element, "VisibleExpression"), element);
        component.PrintableExpression = NormalizeExpression(GetString(element, "PrintableExpression"), element);
        component.ExportableExpression = NormalizeExpression(GetString(element, "ExportableExpression"), element);
        component.Bookmark = GetString(element, "Bookmark");
        component.OutlineExpression = NormalizeLocalExpression(element, GetString(element, "OutlineExpression"));

        string? kindText = GetString(element, "Hyperlink.Kind");
        if (string.IsNullOrWhiteSpace(kindText) || !Enum.TryParse(kindText, true, out ReportHyperlinkKind kind) || kind == ReportHyperlinkKind.None)
        {
            return;
        }

        component.Hyperlink = new ReportHyperlink
        {
            Kind = kind,
            Value = GetString(element, "Hyperlink.Value") ?? string.Empty,
            Expression = NormalizeLocalExpression(element, GetString(element, "Hyperlink.Expression")),
            DetailTarget = kind == ReportHyperlinkKind.DetailPage
                ? GetString(element, "Hyperlink.DetailPageName") ?? GetString(element, "Hyperlink.DetailReportName")
                : GetString(element, "Hyperlink.DetailReportName") ?? GetString(element, "Hyperlink.DetailPageName"),
            DetailParameterName = GetString(element, "Hyperlink.ReportParameter"),
            OpenLinkInNewTab = GetBool(element, "Hyperlink.OpenLinkInNewTab", false),
        };
    }
}
