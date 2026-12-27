using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Word;

/// <summary>
/// 提供 OpenDocument Text（ODF 1.3 .odt）原生文字文档导出能力，保留分页、段落样式与原生表格。
/// </summary>
public sealed class OdtReportExporter : IReportRenderer
{
    private const string MediaType = "application/vnd.oasis.opendocument.text";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace TextNs = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Odt;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] content = WritePackage(context, cancellationToken);
        return Task.FromResult(new RenderResult(RenderFormat.Odt, MediaType, content));
    }

    private static byte[] WritePackage(RenderContext context, CancellationToken cancellationToken)
    {
        XElement automaticStyles = new(Office + "automatic-styles",
            new XElement(Style + "style",
                new XAttribute(Style + "name", "PageBreakP"),
                new XAttribute(Style + "family", "paragraph"),
                new XElement(Style + "paragraph-properties", new XAttribute(Fo + "break-before", "page"))));

        XElement bodyText = new(Office + "text");
        int styleSeq = 1;
        int tableSeq = 1;
        var pages = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages;

        for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pageIdx > 0)
            {
                bodyText.Add(new XElement(TextNs + "p", new XAttribute(TextNs + "style-name", "PageBreakP")));
            }

            ReportLayoutPage page = pages[pageIdx];
            foreach (LayoutBand band in page.Bands)
            {
                List<LayoutComponent> components = band.Components
                    .Where(c => c.IsVisible)
                    .OrderBy(c => c.Bounds.Top)
                    .ThenBy(c => c.Bounds.Left)
                    .ToList();

                foreach (LayoutComponent component in components)
                {
                    AppendComponent(bodyText, automaticStyles, component, ref styleSeq, ref tableSeq, cancellationToken);
                }
            }
        }

        XElement contentRoot = CreateDocumentRoot("document-content");
        contentRoot.Add(automaticStyles, new XElement(Office + "body", bodyText));

        double pageWidth = pages.FirstOrDefault()?.Width is > 0 ? pages[0].Width : 210;
        double pageHeight = pages.FirstOrDefault()?.Height is > 0 ? pages[0].Height : 297;
        XElement stylesRoot = CreateDocumentRoot("document-styles");
        stylesRoot.Add(
            new XElement(Office + "automatic-styles",
                new XElement(Style + "page-layout",
                    new XAttribute(Style + "name", "PM1"),
                    new XElement(Style + "page-layout-properties",
                        new XAttribute(Fo + "page-width", FormatMm(pageWidth)),
                        new XAttribute(Fo + "page-height", FormatMm(pageHeight)),
                        new XAttribute(Fo + "margin", "10mm")))),
            new XElement(Office + "master-styles",
                new XElement(Style + "master-page",
                    new XAttribute(Style + "name", "Standard"),
                    new XAttribute(Style + "page-layout-name", "PM1"))));

        XElement metaRoot = CreateDocumentRoot("document-meta");
        XElement metaNode = new(Office + "meta", new XElement(Dc + "title", context.Title ?? "ArtsReport"));
        if (!string.IsNullOrWhiteSpace(context.Author)) metaNode.Add(new XElement(Dc + "creator", context.Author));
        if (!string.IsNullOrWhiteSpace(context.Subject)) metaNode.Add(new XElement(Dc + "subject", context.Subject));
        metaRoot.Add(metaNode);

        XElement manifestRoot = new(Manifest + "manifest",
            new XAttribute(XNamespace.Xmlns + "manifest", Manifest.NamespaceName),
            new XAttribute(Manifest + "version", "1.3"),
            new XElement(Manifest + "file-entry",
                new XAttribute(Manifest + "full-path", "/"),
                new XAttribute(Manifest + "media-type", MediaType),
                new XAttribute(Manifest + "version", "1.3")),
            new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "content.xml"), new XAttribute(Manifest + "media-type", "text/xml")),
            new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "styles.xml"), new XAttribute(Manifest + "media-type", "text/xml")),
            new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "meta.xml"), new XAttribute(Manifest + "media-type", "text/xml")));

        using MemoryStream memory = new();
        using (ZipArchive archive = new(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (Stream mimeStream = archive.CreateEntry("mimetype", CompressionLevel.NoCompression).Open())
            {
                mimeStream.Write(Encoding.ASCII.GetBytes(MediaType));
            }

            WriteXmlPart(archive, "content.xml", contentRoot);
            WriteXmlPart(archive, "styles.xml", stylesRoot);
            WriteXmlPart(archive, "meta.xml", metaRoot);
            WriteXmlPart(archive, "META-INF/manifest.xml", manifestRoot);
        }

        return memory.ToArray();
    }

    private static void AppendComponent(
        XElement bodyText,
        XElement automaticStyles,
        LayoutComponent component,
        ref int styleSeq,
        ref int tableSeq,
        CancellationToken cancellationToken)
    {
        switch (component.Content)
        {
            case TableLayoutContent table:
                AppendTable(bodyText, table, ref tableSeq, cancellationToken);
                break;
            case TextLayoutContent text:
                AppendParagraph(bodyText, automaticStyles, text.Text, component, text.HorizontalAlignment, ref styleSeq);
                break;
            case RichTextLayoutContent rich:
                AppendParagraph(bodyText, automaticStyles, RichTextPlainTextConverter.ToPlainText(rich), component, TextHorizontalAlignment.Left, ref styleSeq);
                break;
            case CheckBoxLayoutContent check:
                AppendParagraph(bodyText, automaticStyles, ((check.IsChecked ? "[x] " : "[ ] ") + check.Text).Trim(), component, TextHorizontalAlignment.Left, ref styleSeq);
                break;
            case BarcodeLayoutContent barcode:
                AppendParagraph(bodyText, automaticStyles, barcode.Value, component, TextHorizontalAlignment.Center, ref styleSeq);
                break;
            case ZipCodeLayoutContent zip:
                AppendParagraph(bodyText, automaticStyles, zip.Text, component, TextHorizontalAlignment.Left, ref styleSeq);
                break;
            case ContainerLayoutContent or SubreportLayoutContent:
                foreach (LayoutComponent child in component.GetChildren())
                {
                    AppendComponent(bodyText, automaticStyles, child, ref styleSeq, ref tableSeq, cancellationToken);
                }
                break;
        }
    }

    private static void AppendParagraph(
        XElement bodyText,
        XElement automaticStyles,
        string text,
        LayoutComponent style,
        TextHorizontalAlignment alignment,
        ref int styleSeq)
    {
        string styleName = $"P{styleSeq++}";
        XElement pProps = new(Style + "paragraph-properties",
            new XAttribute(Fo + "text-align", alignment switch
            {
                TextHorizontalAlignment.Center => "center",
                TextHorizontalAlignment.Right => "end",
                _ => "start",
            }));
        XElement tProps = new(Style + "text-properties",
            new XAttribute(Fo + "font-size", $"{(style.FontSize ?? 10).ToString("0.##", CultureInfo.InvariantCulture)}pt"));
        if (!string.IsNullOrWhiteSpace(style.FontFamily)) tProps.Add(new XAttribute(Style + "font-name", style.FontFamily));
        if (style.Bold) tProps.Add(new XAttribute(Fo + "font-weight", "bold"));
        if (style.Italic) tProps.Add(new XAttribute(Fo + "font-style", "italic"));
        if (!string.IsNullOrWhiteSpace(style.Foreground) && style.Foreground.StartsWith('#'))
        {
            tProps.Add(new XAttribute(Fo + "color", style.Foreground.Length == 9 ? "#" + style.Foreground[3..] : style.Foreground));
        }

        automaticStyles.Add(new XElement(Style + "style",
            new XAttribute(Style + "name", styleName),
            new XAttribute(Style + "family", "paragraph"),
            pProps,
            tProps));

        bodyText.Add(new XElement(TextNs + "p", new XAttribute(TextNs + "style-name", styleName), text ?? string.Empty));
    }

    private static void AppendTable(XElement bodyText, TableLayoutContent table, ref int tableSeq, CancellationToken cancellationToken)
    {
        int colCount = table.Rows.Select(r => r.Cells.Count).DefaultIfEmpty(1).Max();
        XElement tableEl = new(TableNs + "table",
            new XAttribute(TableNs + "name", $"Table{tableSeq++}"),
            new XElement(TableNs + "table-column", new XAttribute(TableNs + "number-columns-repeated", colCount)));

        HashSet<(int Row, int Col)> covered = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TableLayoutRow row = table.Rows[rowIndex];
            cancellationToken.ThrowIfCancellationRequested();
            XElement rowEl = new(TableNs + "table-row");
            for (int colIndex = 0; colIndex < row.Cells.Count; colIndex++)
            {
                if (covered.Contains((rowIndex, colIndex)))
                {
                    rowEl.Add(new XElement(TableNs + "covered-table-cell"));
                    continue;
                }

                TableLayoutCell cell = row.Cells[colIndex];
                int colSpan = Math.Max(1, cell.ColumnSpan);
                int rowSpan = Math.Max(1, cell.RowSpan);
                for (int r = 0; r < rowSpan; r++)
                {
                    for (int c = 0; c < colSpan; c++)
                    {
                        if (r != 0 || c != 0) covered.Add((rowIndex + r, colIndex + c));
                    }
                }

                XElement cellEl = new(TableNs + "table-cell", new XAttribute(Office + "value-type", "string"));
                if (colSpan > 1) cellEl.Add(new XAttribute(TableNs + "number-columns-spanned", colSpan));
                if (rowSpan > 1) cellEl.Add(new XAttribute(TableNs + "number-rows-spanned", rowSpan));
                cellEl.Add(new XElement(TextNs + "p", cell.Text ?? string.Empty));
                rowEl.Add(cellEl);
            }

            tableEl.Add(rowEl);
        }

        bodyText.Add(tableEl);
    }

    private static XElement CreateDocumentRoot(string localName)
    {
        return new XElement(Office + localName,
            new XAttribute(XNamespace.Xmlns + "office", Office.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "style", Style.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "text", TextNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "table", TableNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "fo", Fo.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "dc", Dc.NamespaceName),
            new XAttribute(Office + "version", "1.3"));
    }

    private static void WriteXmlPart(ZipArchive archive, string entryName, XElement root)
    {
        using Stream stream = archive.CreateEntry(entryName, CompressionLevel.Optimal).Open();
        using XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });
        new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(writer);
    }

    private static string FormatMm(double mm) => $"{mm.ToString("0.###", CultureInfo.InvariantCulture)}mm";
}
