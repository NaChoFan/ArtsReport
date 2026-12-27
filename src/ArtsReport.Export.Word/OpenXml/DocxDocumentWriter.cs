using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Word;

/// <summary>负责写入 DOCX OPC 包和 WordprocessingML 文档主体。</summary>
internal static class DocxDocumentWriter
{
    private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string RelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string DrawingWordprocessingNamespace = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string DrawingNamespace = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string PictureNamespace = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private const string WordprocessingShapeNamespace = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";

    /// <summary>把分页布局写成最小但符合标准的 DOCX 包。</summary>
    internal static byte[] Write(ReportLayoutDocument document, string? title, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        IReadOnlyList<PreparedDocxPage> pages = PreparePages(document);
        IReadOnlyList<DocxImage> images = CollectImages(pages.SelectMany(page => page.Components));
        using MemoryStream output = new();
        using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteTextEntry(archive, "[Content_Types].xml", writer => WriteContentTypes(writer, images));
            WriteTextEntry(archive, "_rels/.rels", WritePackageRelationships);
            WriteTextEntry(archive, "docProps/core.xml", writer => WriteCoreProperties(writer, title));
            WriteTextEntry(archive, "word/_rels/document.xml.rels", writer => WriteDocumentRelationships(writer, images));
            WriteTextEntry(archive, "word/styles.xml", WriteStyles);
            WriteTextEntry(archive, "word/document.xml", writer => WriteDocument(writer, pages, images, cancellationToken));
            foreach (DocxImage image in images)
            {
                ZipArchiveEntry entry = archive.CreateEntry($"word/media/image{image.Id}.{image.Extension}", CompressionLevel.Optimal);
                using Stream stream = entry.Open();
                stream.Write(image.Content);
            }
        }
        return output.ToArray();
    }

    private static void WriteTextEntry(ZipArchive archive, string path, Action<XmlWriter> write)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), Indent = true, CloseOutput = false });
        write(writer);
    }

    private static void WriteContentTypes(XmlWriter writer, IReadOnlyList<DocxImage> images)
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
        WriteContentType(writer, "Default", "Extension", "rels", "application/vnd.openxmlformats-package.relationships+xml");
        WriteContentType(writer, "Default", "Extension", "xml", "application/xml");
        if (images.Any(image => image.Extension == "png")) WriteContentType(writer, "Default", "Extension", "png", "image/png");
        if (images.Any(image => image.Extension == "jpg")) WriteContentType(writer, "Default", "Extension", "jpg", "image/jpeg");
        WriteContentType(writer, "Override", "PartName", "/word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");
        WriteContentType(writer, "Override", "PartName", "/word/styles.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml");
        WriteContentType(writer, "Override", "PartName", "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
        writer.WriteEndElement();
    }

    private static void WriteContentType(XmlWriter writer, string element, string keyName, string keyValue, string contentType)
    {
        writer.WriteStartElement(element);
        writer.WriteAttributeString(keyName, keyValue);
        writer.WriteAttributeString("ContentType", contentType);
        writer.WriteEndElement();
    }

    private static void WritePackageRelationships(XmlWriter writer)
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
        WriteRelationship(writer, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "word/document.xml");
        WriteRelationship(writer, "rId2", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml");
        writer.WriteEndElement();
    }

    private static void WriteDocumentRelationships(XmlWriter writer, IReadOnlyList<DocxImage> images)
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
        WriteRelationship(writer, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
        foreach (DocxImage image in images) WriteRelationship(writer, image.RelationshipId, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", $"media/image{image.Id}.{image.Extension}");
        writer.WriteEndElement();
    }

    private static void WriteRelationship(XmlWriter writer, string id, string type, string target)
    {
        writer.WriteStartElement("Relationship");
        writer.WriteAttributeString("Id", id);
        writer.WriteAttributeString("Type", type);
        writer.WriteAttributeString("Target", target);
        writer.WriteEndElement();
    }

    private static void WriteCoreProperties(XmlWriter writer, string? title)
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("cp", "coreProperties", "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");
        writer.WriteAttributeString("xmlns", "dc", null, "http://purl.org/dc/elements/1.1/");
        writer.WriteAttributeString("xmlns", "dcterms", null, "http://purl.org/dc/terms/");
        writer.WriteStartElement("dc", "title", "http://purl.org/dc/elements/1.1/");
        writer.WriteString(string.IsNullOrWhiteSpace(title) ? "ArtsReport" : title);
        writer.WriteEndElement();
        writer.WriteStartElement("dc", "creator", "http://purl.org/dc/elements/1.1/");
        writer.WriteString("ArtsReport");
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteStyles(XmlWriter writer)
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("w", "styles", WordNamespace);
        writer.WriteStartElement("w", "style", WordNamespace);
        writer.WriteAttributeString("w", "type", WordNamespace, "paragraph");
        writer.WriteAttributeString("w", "default", WordNamespace, "1");
        writer.WriteAttributeString("w", "styleId", WordNamespace, "Normal");
        writer.WriteStartElement("w", "name", WordNamespace);
        writer.WriteAttributeString("w", "val", WordNamespace, "Normal");
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteDocument(XmlWriter writer, IReadOnlyList<PreparedDocxPage> pages, IReadOnlyList<DocxImage> images, CancellationToken cancellationToken)
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("w", "document", WordNamespace);
        writer.WriteAttributeString("xmlns", "r", null, RelationshipNamespace);
        writer.WriteStartElement("w", "body", WordNamespace);
        int nextObjectId = 1;
        for (int pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PreparedDocxPage page = pages[pageIndex];
            // 展开后的布局顺序就是绘制层序；不能按坐标重排，也不能把图片集中放到底层。
            foreach (LayoutComponent component in page.Components)
            {
                WriteComponent(writer, component, images.FirstOrDefault(image => ReferenceEquals(image.Component, component)), ref nextObjectId);
            }
            if (pageIndex < pages.Count - 1) WriteSectionBreakParagraph(writer, page.Page);
        }
        WriteSectionProperties(writer, pages.LastOrDefault()?.Page);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteComponent(XmlWriter writer, LayoutComponent component, DocxImage? image, ref int nextObjectId)
    {
        if (component.Content is TableLayoutContent table)
        {
            WriteTable(writer, table, component);
            return;
        }
        if (image is not null)
        {
            WriteImageParagraph(writer, image, nextObjectId++);
            return;
        }
        if (component.Content is PictureLayoutContent missingPicture)
        {
            if (missingPicture.ShowErrorImage)
                WriteTextBoxParagraph(writer, component, $"▧ {missingPicture.Source}", TextVerticalAlignment.Center, nextObjectId++);
            return;
        }
        if (component.Content is TextLayoutContent text)
        {
            if (text.IsCellular && text.Cells.Count > 0)
            {
                WriteCellularTextBoxParagraph(writer, component, text, nextObjectId++);
                return;
            }
            WriteTextBoxParagraph(writer, component, text.Text, text.VerticalAlignment, nextObjectId++);
            return;
        }
        if (component.Content is ZipCodeLayoutContent zipCode)
        {
            // Word 不提供 GOST 邮编原生对象；保留绝对坐标并输出可编辑的等距数字，避免退化为组件名称占位。
            WriteTextBoxParagraph(writer, component, string.Join(" ", zipCode.Text.ToCharArray()), TextVerticalAlignment.Center, nextObjectId++);
            return;
        }
        if (component.Content is RichTextLayoutContent richText)
        {
            string content = RichTextPlainTextConverter.ToPlainText(richText);
            IReadOnlyList<RichTextLayoutRun>? runs = richText.IsRtf && richText.ConvertRichText
                ? RichTextPlainTextConverter.GetRtfDisplayRuns(richText)
                : null;
            WriteTextBoxParagraph(writer, component, content, TextVerticalAlignment.Top, nextObjectId++, runs);
            return;
        }
        if (component.Content is CheckBoxLayoutContent checkBox)
        {
            WriteTextBoxParagraph(writer, component, $"{CheckBoxSymbolFormatter.GetSymbol(checkBox)} {checkBox.Text}", TextVerticalAlignment.Center, nextObjectId++);
            return;
        }
        if (component.Content is ShapeLayoutContent shape)
        {
            WriteVectorShapeParagraph(writer, component, shape.Kind switch { ShapeKind.RoundedRectangle => "roundRect", ShapeKind.Ellipse => "ellipse", ShapeKind.Triangle => "triangle", ShapeKind.Diamond => "diamond", _ => "rect" }, shape.FillColor, shape.StrokeColor, shape.StrokeWidth, false, nextObjectId++);
            return;
        }
        if (component.Content is LineLayoutContent line)
        {
            WriteVectorShapeParagraph(writer, component, "line", null, line.Color, line.StrokeWidth, line.Reverse, nextObjectId++, line);
            return;
        }
        if (component.Content is ContainerLayoutContent)
        {
            // 子对象已在 PreparePages 中展开；此处仅保留容器自身的背景和边框。
            if (!string.IsNullOrWhiteSpace(component.Background) || component.BorderLines != ReportBorderLines.None)
                WriteVectorShapeParagraph(writer, component, "rect", component.Background,
                    component.BorderLines == ReportBorderLines.None ? null : component.BorderColor,
                    ReportBorderWidthConverter.ToPoints(component.BorderWidth), false, nextObjectId++);
            return;
        }
        WriteParagraph(writer, GetComponentText(component), component, null);
    }

    /// <summary>按布局组件的页面坐标和尺寸写入浮动 DrawingML 图片。</summary>
    private static void WriteImageParagraph(XmlWriter writer, DocxImage image, int objectId)
    {
        // 条码和图表也复用图片 Drawing 写出；只有真实 Picture 才携带下列商业属性。
        PictureLayoutContent picture = image.Component.Content as PictureLayoutContent ?? new PictureLayoutContent();
        long offsetX = ToEnglishMetricUnits(picture.PaddingLeft);
        long offsetY = ToEnglishMetricUnits(picture.PaddingTop);
        long width = ToEnglishMetricUnits(Math.Max(.1, image.Component.Bounds.Width - picture.PaddingLeft - picture.PaddingRight));
        long height = ToEnglishMetricUnits(Math.Max(.1, image.Component.Bounds.Height - picture.PaddingTop - picture.PaddingBottom));
        // 媒体关系编号只标识包内资源，绘图ID和层级必须来自统一输出序列。
        WriteAnchorStart(writer, image.Component, objectId,
            string.IsNullOrWhiteSpace(image.Component.SourceName) ? $"图片 {image.Id}" : image.Component.SourceName);
        writer.WriteStartElement("a", "graphic", DrawingNamespace);
        writer.WriteStartElement("a", "graphicData", DrawingNamespace); writer.WriteAttributeString("uri", PictureNamespace);
        writer.WriteStartElement("pic", "pic", PictureNamespace);
        writer.WriteStartElement("pic", "nvPicPr", PictureNamespace); writer.WriteStartElement("pic", "cNvPr", PictureNamespace); writer.WriteAttributeString("id", "0"); writer.WriteAttributeString("name", $"image{image.Id}.{image.Extension}"); writer.WriteEndElement(); writer.WriteElementString("pic", "cNvPicPr", PictureNamespace, string.Empty); writer.WriteEndElement();
        writer.WriteStartElement("pic", "blipFill", PictureNamespace);
        writer.WriteStartElement("a", "blip", DrawingNamespace); writer.WriteAttributeString("r", "embed", RelationshipNamespace, image.RelationshipId);
        if (picture.Grayscale) writer.WriteElementString("a", "grayscl", DrawingNamespace, string.Empty);
        if (picture.Transparency > 0)
        {
            writer.WriteStartElement("a", "alphaModFix", DrawingNamespace);
            writer.WriteAttributeString("amt", Math.Round((1 - Math.Clamp(picture.Transparency, 0, 1)) * 100000).ToString(CultureInfo.InvariantCulture));
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        if (picture.Tile)
        {
            writer.WriteStartElement("a", "tile", DrawingNamespace); writer.WriteAttributeString("algn", "tl"); writer.WriteEndElement();
        }
        else
        {
            writer.WriteStartElement("a", "stretch", DrawingNamespace); writer.WriteElementString("a", "fillRect", DrawingNamespace, string.Empty); writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteStartElement("pic", "spPr", PictureNamespace); writer.WriteStartElement("a", "xfrm", DrawingNamespace);
        if (picture.Angle != 0) writer.WriteAttributeString("rot", (picture.Angle * 60000L).ToString(CultureInfo.InvariantCulture));
        writer.WriteStartElement("a", "off", DrawingNamespace); writer.WriteAttributeString("x", offsetX.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("y", offsetY.ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteStartElement("a", "ext", DrawingNamespace); writer.WriteAttributeString("cx", width.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", height.ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteStartElement("a", "prstGeom", DrawingNamespace); writer.WriteAttributeString("prst", GetPicturePresetGeometry(picture.Shape)); writer.WriteElementString("a", "avLst", DrawingNamespace, string.Empty); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        WriteAnchorEnd(writer);
    }

    /// <summary>把图片裁剪形状映射为 Office 可编辑预设几何。</summary>
    private static string GetPicturePresetGeometry(PictureShape shape) => shape switch
    {
        PictureShape.RoundRectangle => "roundRect",
        PictureShape.Ellipse => "ellipse",
        PictureShape.Triangle => "triangle",
        PictureShape.Diamond => "diamond",
        _ => "rect",
    };

    /// <summary>写入具有可编辑文字和报表样式的 Word DrawingML 文本框。</summary>
    private static void WriteTextBoxParagraph(XmlWriter writer, LayoutComponent component, string text, TextVerticalAlignment verticalAlignment, int objectId, IReadOnlyList<RichTextLayoutRun>? richTextRuns = null)
    {
        long width = ToEnglishMetricUnits(component.Bounds.Width);
        long height = ToEnglishMetricUnits(component.Bounds.Height);
        WriteAnchorStart(writer, component, objectId, string.IsNullOrWhiteSpace(component.SourceName) ? $"文本框 {objectId}" : component.SourceName);
        writer.WriteStartElement("a", "graphic", DrawingNamespace);
        writer.WriteStartElement("a", "graphicData", DrawingNamespace); writer.WriteAttributeString("uri", WordprocessingShapeNamespace);
        writer.WriteStartElement("wps", "wsp", WordprocessingShapeNamespace);
        writer.WriteStartElement("wps", "cNvSpPr", WordprocessingShapeNamespace); writer.WriteAttributeString("txBox", "1"); writer.WriteEndElement();
        writer.WriteStartElement("wps", "spPr", WordprocessingShapeNamespace);
        writer.WriteStartElement("a", "xfrm", DrawingNamespace);
        // 与布局及Excel一致：正值顺时针，先归一化再转换为六万分之一度，避免大角度溢出。
        if (component.Content is TextLayoutContent rotated && double.IsFinite(rotated.Angle) && rotated.Angle != 0)
            writer.WriteAttributeString("rot", Math.Round(rotated.Angle % 360 * 60000).ToString(CultureInfo.InvariantCulture));
        writer.WriteStartElement("a", "off", DrawingNamespace); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement();
        writer.WriteStartElement("a", "ext", DrawingNamespace); writer.WriteAttributeString("cx", width.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", height.ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteEndElement();
        WriteTextBoxAppearance(writer, component);
        writer.WriteEndElement();
        writer.WriteStartElement("wps", "txbx", WordprocessingShapeNamespace);
        writer.WriteStartElement("w", "txbxContent", WordNamespace);
        if (richTextRuns is { Count: > 0 }) WriteRichTextParagraph(writer, richTextRuns, component);
        else WriteParagraph(writer, text, component, null);
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteStartElement("wps", "bodyPr", WordprocessingShapeNamespace);
        writer.WriteAttributeString("lIns", "0"); writer.WriteAttributeString("tIns", "0");
        writer.WriteAttributeString("rIns", "0"); writer.WriteAttributeString("bIns", "0");
        // 仅普通文本有换行开关；富文本及占位内容维持默认换行，不能被上一对象状态污染。
        writer.WriteAttributeString("wrap", component.Content is TextLayoutContent { WordWrap: false } ? "none" : "square");
        writer.WriteAttributeString("anchor", verticalAlignment switch { TextVerticalAlignment.Center => "ctr", TextVerticalAlignment.Bottom => "b", _ => "t" });
        writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        WriteAnchorEnd(writer);
    }

    /// <summary>普通文字、富文本及占位文本共用背景与选择性边框；分格文本的格阵样式仍由原生表格负责。</summary>
    private static void WriteTextBoxAppearance(XmlWriter writer, LayoutComponent component)
    {
        DrawingMlTextBoxGeometry.Create(component.BorderLines).WriteTo(writer);
        string? fill = NormalizeColor(component.Background);
        if (fill is null) writer.WriteElementString("a", "noFill", DrawingNamespace, string.Empty);
        else WriteSolidColor(writer, fill);
        writer.WriteStartElement("a", "ln", DrawingNamespace);
        if ((component.BorderLines & ReportBorderLines.All) == ReportBorderLines.None)
            writer.WriteElementString("a", "noFill", DrawingNamespace, string.Empty);
        else
        {
            writer.WriteAttributeString("w", DrawingMlTextBoxGeometry.GetBorderWidth(component.BorderWidth).ToString(CultureInfo.InvariantCulture));
            WriteSolidColor(writer, NormalizeColor(component.BorderColor) ?? "000000");
        }
        writer.WriteEndElement();
    }

    /// <summary>
    /// 把分格文本写为绝对定位文本框中的原生 Word 表格。
    /// 每个字符仍是可编辑单元格，间距使用无边框的窄行窄列表达，避免栅格化后无法修改票据内容。
    /// </summary>
    private static void WriteCellularTextBoxParagraph(XmlWriter writer, LayoutComponent component, TextLayoutContent content, int objectId)
    {
        long width = ToEnglishMetricUnits(component.Bounds.Width);
        long height = ToEnglishMetricUnits(component.Bounds.Height);
        WriteAnchorStart(writer, component, objectId, string.IsNullOrWhiteSpace(component.SourceName) ? $"分格文本 {objectId}" : component.SourceName);
        writer.WriteStartElement("a", "graphic", DrawingNamespace);
        writer.WriteStartElement("a", "graphicData", DrawingNamespace); writer.WriteAttributeString("uri", WordprocessingShapeNamespace);
        writer.WriteStartElement("wps", "wsp", WordprocessingShapeNamespace);
        writer.WriteStartElement("wps", "cNvSpPr", WordprocessingShapeNamespace); writer.WriteAttributeString("txBox", "1"); writer.WriteEndElement();
        writer.WriteStartElement("wps", "spPr", WordprocessingShapeNamespace);
        writer.WriteStartElement("a", "xfrm", DrawingNamespace); writer.WriteStartElement("a", "off", DrawingNamespace); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement(); writer.WriteStartElement("a", "ext", DrawingNamespace); writer.WriteAttributeString("cx", width.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", height.ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("a", "prstGeom", DrawingNamespace); writer.WriteAttributeString("prst", "rect"); writer.WriteElementString("a", "avLst", DrawingNamespace, string.Empty); writer.WriteEndElement();
        writer.WriteElementString("a", "noFill", DrawingNamespace, string.Empty); writer.WriteStartElement("a", "ln", DrawingNamespace); writer.WriteElementString("a", "noFill", DrawingNamespace, string.Empty); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("wps", "txbx", WordprocessingShapeNamespace);
        writer.WriteStartElement("w", "txbxContent", WordNamespace);
        WriteCellularTable(writer, component, content);
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteStartElement("wps", "bodyPr", WordprocessingShapeNamespace);
        foreach (string inset in new[] { "lIns", "tIns", "rIns", "bIns" }) writer.WriteAttributeString(inset, "0");
        writer.WriteAttributeString("anchor", "t");
        writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        WriteAnchorEnd(writer);
    }

    /// <summary>把布局层已经确定的完整字符格阵写为固定布局 WordprocessingML 表格。</summary>
    private static void WriteCellularTable(XmlWriter writer, LayoutComponent style, TextLayoutContent content)
    {
        List<IGrouping<double, CellularTextLayoutCell>> rows = content.Cells
            .GroupBy(cell => Math.Round(cell.Bounds.Top, 6))
            .OrderBy(group => group.Key)
            .ToList();
        if (rows.Count == 0) return;
        List<CellularTextLayoutCell> firstRow = rows[0].OrderBy(cell => cell.Bounds.Left).ToList();
        if (firstRow.Count == 0) return;

        double horizontalSpacing = firstRow.Count > 1
            ? Math.Max(0, firstRow[1].Bounds.Left - firstRow[0].Bounds.Right)
            : 0;
        double verticalSpacing = rows.Count > 1
            ? Math.Max(0, rows[1].First().Bounds.Top - rows[0].First().Bounds.Bottom)
            : 0;
        List<double> gridWidths = [];
        for (int column = 0; column < firstRow.Count; column++)
        {
            gridWidths.Add(firstRow[column].Bounds.Width);
            if (horizontalSpacing > .001 && column < firstRow.Count - 1) gridWidths.Add(horizontalSpacing);
        }

        writer.WriteStartElement("w", "tbl", WordNamespace);
        writer.WriteStartElement("w", "tblPr", WordNamespace);
        writer.WriteStartElement("w", "tblW", WordNamespace); writer.WriteAttributeString("w", "w", WordNamespace, Math.Max(1, ToTwips(gridWidths.Sum())).ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("w", "type", WordNamespace, "dxa"); writer.WriteEndElement();
        WriteCellularTableBorders(writer, bordered: false, style.BorderColor, style.BorderWidth);
        writer.WriteStartElement("w", "tblLayout", WordNamespace); writer.WriteAttributeString("w", "type", WordNamespace, "fixed"); writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteStartElement("w", "tblGrid", WordNamespace);
        foreach (double gridWidth in gridWidths)
        {
            writer.WriteStartElement("w", "gridCol", WordNamespace); writer.WriteAttributeString("w", "w", WordNamespace, Math.Max(1, ToTwips(gridWidth)).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement();
        }
        writer.WriteEndElement();

        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            List<CellularTextLayoutCell> cells = rows[rowIndex].OrderBy(cell => cell.Bounds.Left).ToList();
            WriteCellularRow(writer, style, cells, gridWidths, cells[0].Bounds.Height, horizontalSpacing > .001);
            if (verticalSpacing > .001 && rowIndex < rows.Count - 1)
            {
                WriteCellularSpacerRow(writer, style, gridWidths, verticalSpacing);
            }
        }
        writer.WriteEndElement();
    }

    /// <summary>写入一行真实字符格，并在字符格之间插入无边框间距格。</summary>
    private static void WriteCellularRow(XmlWriter writer, LayoutComponent style, IReadOnlyList<CellularTextLayoutCell> cells, IReadOnlyList<double> gridWidths, double height, bool hasSpacingColumns)
    {
        writer.WriteStartElement("w", "tr", WordNamespace);
        WriteExactRowHeight(writer, height);
        int cellIndex = 0;
        for (int gridIndex = 0; gridIndex < gridWidths.Count; gridIndex++)
        {
            bool spacer = hasSpacingColumns && gridIndex % 2 == 1;
            string text = spacer || cellIndex >= cells.Count ? string.Empty : cells[cellIndex++].Text;
            WriteCellularCell(writer, style, text, gridWidths[gridIndex], bordered: !spacer);
        }
        writer.WriteEndElement();
    }

    /// <summary>写入横向间距对应的空白行，全部格均不显示边框。</summary>
    private static void WriteCellularSpacerRow(XmlWriter writer, LayoutComponent style, IReadOnlyList<double> gridWidths, double height)
    {
        writer.WriteStartElement("w", "tr", WordNamespace);
        WriteExactRowHeight(writer, height);
        foreach (double width in gridWidths) WriteCellularCell(writer, style, string.Empty, width, bordered: false);
        writer.WriteEndElement();
    }

    /// <summary>写入字符格或间距格；字符格固定居中，间距格显式使用 nil 边框。</summary>
    private static void WriteCellularCell(XmlWriter writer, LayoutComponent style, string text, double width, bool bordered)
    {
        writer.WriteStartElement("w", "tc", WordNamespace);
        writer.WriteStartElement("w", "tcPr", WordNamespace);
        writer.WriteStartElement("w", "tcW", WordNamespace); writer.WriteAttributeString("w", "w", WordNamespace, Math.Max(1, ToTwips(width)).ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("w", "type", WordNamespace, "dxa"); writer.WriteEndElement();
        WriteCellularTableBorders(writer, bordered, style.BorderColor, style.BorderWidth, "tcBorders");
        string? background = NormalizeColor(style.Background);
        if (bordered && background is not null) { writer.WriteStartElement("w", "shd", WordNamespace); writer.WriteAttributeString("w", "val", WordNamespace, "clear"); writer.WriteAttributeString("w", "fill", WordNamespace, background); writer.WriteEndElement(); }
        writer.WriteStartElement("w", "vAlign", WordNamespace); writer.WriteAttributeString("w", "val", WordNamespace, "center"); writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteStartElement("w", "p", WordNamespace);
        writer.WriteStartElement("w", "pPr", WordNamespace);
        writer.WriteStartElement("w", "spacing", WordNamespace); writer.WriteAttributeString("w", "before", WordNamespace, "0"); writer.WriteAttributeString("w", "after", WordNamespace, "0"); writer.WriteEndElement();
        writer.WriteStartElement("w", "jc", WordNamespace); writer.WriteAttributeString("w", "val", WordNamespace, "center"); writer.WriteEndElement();
        writer.WriteEndElement();
        if (!string.IsNullOrEmpty(text)) WriteRun(writer, text, style, null);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    /// <summary>写入精确行高及可选重复表头标记，防止Word撑开格阵；未指定有效行高时只写表头语义。</summary>
    private static void WriteExactRowHeight(XmlWriter writer, double height, bool repeatHeader = false)
    {
        bool hasHeight = double.IsFinite(height) && height > 0;
        if (!hasHeight && !repeatHeader) return;
        writer.WriteStartElement("w", "trPr", WordNamespace);
        if (hasHeight)
        {
            writer.WriteStartElement("w", "trHeight", WordNamespace); writer.WriteAttributeString("w", "val", WordNamespace, Math.Max(1, ToTwips(height)).ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("w", "hRule", WordNamespace, "exact"); writer.WriteEndElement();
        }
        if (repeatHeader) writer.WriteElementString("w", "tblHeader", WordNamespace, string.Empty);
        writer.WriteEndElement();
    }

    /// <summary>写入字符格四边或明确的无边框定义。</summary>
    private static void WriteCellularTableBorders(XmlWriter writer, bool bordered, string? color, double width, string elementName = "tblBorders")
        => WriteBorders(writer, bordered ? ReportBorderLines.All : ReportBorderLines.None, color, width, elementName);

    /// <summary>统一写入表格或单元格边框；未选中的边显式为nil，避免继承表格默认实线。</summary>
    private static void WriteBorders(XmlWriter writer, ReportBorderLines lines, string? color, double width, string elementName)
    {
        writer.WriteStartElement("w", elementName, WordNamespace);
        // 模型宽度是像素；先转磅再量化为Word八分之一磅，限制到其合法范围。
        foreach (string side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
        {
            // 单元格边框只允许四边；insideH/insideV 仅用于表格级边框定义。
            if (elementName == "tcBorders" && (side == "insideH" || side == "insideV")) continue;
            bool bordered = side switch
            {
                "top" => lines.HasFlag(ReportBorderLines.Top),
                "left" => lines.HasFlag(ReportBorderLines.Left),
                "bottom" => lines.HasFlag(ReportBorderLines.Bottom),
                "right" => lines.HasFlag(ReportBorderLines.Right),
                _ => lines == ReportBorderLines.All,
            };
            WriteBorderEdge(writer, side, new() { Visible = bordered, Color = color ?? "#000000", Width = width });
        }
        writer.WriteEndElement();
    }

    /// <summary>表格通用边和单格独立边共用Word量化与nil写入，不在合并延续行制造内部接缝。</summary>
    private static void WriteBorderEdge(XmlWriter writer, string side, ResolvedTableCellBorder border)
    {
        writer.WriteStartElement("w", side, WordNamespace);
        writer.WriteAttributeString("w", "val", WordNamespace, border.Visible ? "single" : "nil");
        if (border.Visible)
        {
            int size = (int)Math.Round(Math.Clamp(ReportBorderWidthConverter.ToPoints(border.Width) * 8, 2, 96));
            writer.WriteAttributeString("w", "sz", WordNamespace, size.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("w", "color", WordNamespace, NormalizeColor(border.Color) ?? "000000");
        }
        writer.WriteEndElement();
    }

    /// <summary>运行单格四边先解析覆盖与继承，再应用当前合并延续段的边线裁剪。</summary>
    private static void WriteTableCellBorders(XmlWriter writer, LayoutComponent style, TableLayoutCell cell, ReportBorderLines mask)
    {
        writer.WriteStartElement("w", "tcBorders", WordNamespace);
        // CT_TcBorders有固定子节点顺序，不能沿用画布左/上/右/下的绘制顺序。
        foreach (var (line, name) in new[] { (ReportBorderLines.Top, "top"), (ReportBorderLines.Left, "left"), (ReportBorderLines.Bottom, "bottom"), (ReportBorderLines.Right, "right") })
        {
            var border = TableCellBorderResolver.Resolve(style, cell, line);
            WriteBorderEdge(writer, name, border with { Visible = border.Visible && mask.HasFlag(line) });
        }
        writer.WriteEndElement();
    }

    /// <summary>写入可在 Word 中继续编辑的预设几何形状或直线。</summary>
    private static void WriteVectorShapeParagraph(XmlWriter writer, LayoutComponent component, string presetGeometry, string? fillColor, string? strokeColor, double strokeWidth, bool reverse, int objectId, LineLayoutContent? lineOptions = null)
    {
        long width = ToEnglishMetricUnits(component.Bounds.Width);
        long height = ToEnglishMetricUnits(component.Bounds.Height);
        WriteAnchorStart(writer, component, objectId, string.IsNullOrWhiteSpace(component.SourceName) ? $"形状 {objectId}" : component.SourceName);
        writer.WriteStartElement("a", "graphic", DrawingNamespace); writer.WriteStartElement("a", "graphicData", DrawingNamespace); writer.WriteAttributeString("uri", WordprocessingShapeNamespace); writer.WriteStartElement("wps", "wsp", WordprocessingShapeNamespace); writer.WriteElementString("wps", "cNvSpPr", WordprocessingShapeNamespace, string.Empty); writer.WriteStartElement("wps", "spPr", WordprocessingShapeNamespace);
        writer.WriteStartElement("a", "xfrm", DrawingNamespace); if (reverse) writer.WriteAttributeString("flipV", "1"); writer.WriteStartElement("a", "off", DrawingNamespace); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement(); writer.WriteStartElement("a", "ext", DrawingNamespace); writer.WriteAttributeString("cx", width.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", height.ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteEndElement();
        if (component.Content is ShapeLayoutContent { Kind: ShapeKind.Polyline or ShapeKind.Polygon } path)
            Common.OfficeShapeGeometry.Drawing(path.Kind, path.Points).WriteTo(writer);
        else
        {
            writer.WriteStartElement("a", "prstGeom", DrawingNamespace); writer.WriteAttributeString("prst", presetGeometry); writer.WriteElementString("a", "avLst", DrawingNamespace, string.Empty); writer.WriteEndElement();
        }
        string? fill = NormalizeColor(fillColor); if (fill is null) writer.WriteElementString("a", "noFill", DrawingNamespace, string.Empty); else WriteSolidColor(writer, fill);
        writer.WriteStartElement("a", "ln", DrawingNamespace);
        if (string.IsNullOrWhiteSpace(strokeColor)) writer.WriteElementString("a", "noFill", DrawingNamespace, string.Empty);
        else
        {
            writer.WriteAttributeString("w", Math.Max(1, (long)Math.Round(Math.Max(.1, strokeWidth) * 12700)).ToString(CultureInfo.InvariantCulture));
            WriteSolidColor(writer, NormalizeColor(strokeColor) ?? "000000");
            if (lineOptions is not null)
            {
                WriteLineDash(writer, lineOptions.DashPattern);
                WriteLineEnd(writer, "headEnd", lineOptions.StartCap);
                WriteLineEnd(writer, "tailEnd", lineOptions.EndCap);
            }
        }
        writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteStartElement("wps", "bodyPr", WordprocessingShapeNamespace); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        WriteAnchorEnd(writer);
    }

    /// <summary>把自定义虚线节奏写为 DrawingML 可编辑的 dash/space 对。</summary>
    private static void WriteLineDash(XmlWriter writer, IReadOnlyList<double> pattern)
    {
        if (pattern.Count == 0) return;
        writer.WriteStartElement("a", "custDash", DrawingNamespace);
        for (int index = 0; index + 1 < pattern.Count; index += 2)
        {
            writer.WriteStartElement("a", "ds", DrawingNamespace);
            writer.WriteAttributeString("d", Math.Max(1, (long)Math.Round(pattern[index] * 100000)).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("sp", Math.Max(1, (long)Math.Round(pattern[index + 1] * 100000)).ToString(CultureInfo.InvariantCulture));
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    /// <summary>把 FastReport 线帽映射为 DrawingML 原生起点或终点标记。</summary>
    private static void WriteLineEnd(XmlWriter writer, string elementName, LineCapSettings cap)
    {
        if (cap.Style == LineCapStyle.None) return;
        writer.WriteStartElement("a", elementName, DrawingNamespace);
        writer.WriteAttributeString("type", cap.Style switch { LineCapStyle.Circle => "oval", LineCapStyle.Square => "square", LineCapStyle.Diamond => "diamond", _ => "triangle" });
        writer.WriteAttributeString("w", GetLineEndSize(cap.Width));
        writer.WriteAttributeString("len", GetLineEndSize(cap.Height));
        writer.WriteEndElement();
    }

    private static string GetLineEndSize(double value) => value < 6 ? "sm" : value > 10 ? "lg" : "med";

    /// <summary>写入 DrawingML 的六位 RGB 实色填充。</summary>
    private static void WriteSolidColor(XmlWriter writer, string color)
    {
        writer.WriteStartElement("a", "solidFill", DrawingNamespace); writer.WriteStartElement("a", "srgbClr", DrawingNamespace); writer.WriteAttributeString("val", color); writer.WriteEndElement(); writer.WriteEndElement();
    }

    /// <summary>写入媒体与文本框共享的页面绝对定位 Anchor 前导结构。</summary>
    private static void WriteAnchorStart(XmlWriter writer, LayoutComponent component, int objectId, string name)
    {
        writer.WriteStartElement("w", "p", WordNamespace); writer.WriteStartElement("w", "r", WordNamespace); writer.WriteStartElement("w", "drawing", WordNamespace); writer.WriteStartElement("wp", "anchor", DrawingWordprocessingNamespace);
        writer.WriteAttributeString("distT", "0"); writer.WriteAttributeString("distB", "0"); writer.WriteAttributeString("distL", "0"); writer.WriteAttributeString("distR", "0"); writer.WriteAttributeString("simplePos", "0"); writer.WriteAttributeString("relativeHeight", objectId.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("behindDoc", "0"); writer.WriteAttributeString("locked", "0"); writer.WriteAttributeString("layoutInCell", "1"); writer.WriteAttributeString("allowOverlap", "1");
        writer.WriteStartElement("wp", "simplePos", DrawingWordprocessingNamespace); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement();
        writer.WriteStartElement("wp", "positionH", DrawingWordprocessingNamespace); writer.WriteAttributeString("relativeFrom", "page"); writer.WriteElementString("wp", "posOffset", DrawingWordprocessingNamespace, ToPositionEnglishMetricUnits(component.Bounds.Left).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement();
        writer.WriteStartElement("wp", "positionV", DrawingWordprocessingNamespace); writer.WriteAttributeString("relativeFrom", "page"); writer.WriteElementString("wp", "posOffset", DrawingWordprocessingNamespace, ToPositionEnglishMetricUnits(component.Bounds.Top).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement();
        writer.WriteStartElement("wp", "extent", DrawingWordprocessingNamespace); writer.WriteAttributeString("cx", ToEnglishMetricUnits(component.Bounds.Width).ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", ToEnglishMetricUnits(component.Bounds.Height).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement();
        writer.WriteStartElement("wp", "effectExtent", DrawingWordprocessingNamespace); foreach (string side in new[] { "l", "t", "r", "b" }) writer.WriteAttributeString(side, "0"); writer.WriteEndElement(); writer.WriteElementString("wp", "wrapNone", DrawingWordprocessingNamespace, string.Empty);
        writer.WriteStartElement("wp", "docPr", DrawingWordprocessingNamespace); writer.WriteAttributeString("id", objectId.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("name", name); writer.WriteEndElement(); writer.WriteStartElement("wp", "cNvGraphicFramePr", DrawingWordprocessingNamespace); writer.WriteStartElement("a", "graphicFrameLocks", DrawingNamespace); writer.WriteAttributeString("noChangeAspect", "1"); writer.WriteEndElement(); writer.WriteEndElement();
    }

    /// <summary>关闭 Anchor 及其承载段落。</summary>
    private static void WriteAnchorEnd(XmlWriter writer) { writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement(); }

    private static string GetComponentText(LayoutComponent component) => component.Content switch
    {
        TextLayoutContent text => text.Text,
        ZipCodeLayoutContent zipCode => zipCode.Text,
        RichTextLayoutContent rich => RichTextPlainTextConverter.ToPlainText(rich),
        CheckBoxLayoutContent checkBox => $"{CheckBoxSymbolFormatter.GetSymbol(checkBox)} {checkBox.Text}",
        BarcodeLayoutContent barcode => $"[{barcode.Kind}] {barcode.Value}",
        ChartLayoutContent chart => string.IsNullOrWhiteSpace(chart.DiagnosticMessage) ? $"[图表] {chart.Title}" : $"[图表] {chart.DiagnosticMessage}",
        PictureLayoutContent picture => picture.ShowErrorImage ? $"▧ {picture.Source}" : string.Empty,
        SubreportLayoutContent subreport => $"[子报表] {subreport.TemplateReference}",
        _ => string.IsNullOrWhiteSpace(component.SourceName) ? $"[{component.ComponentKind}]" : $"[{component.ComponentKind}] {component.SourceName}",
    };

    private static void WriteParagraph(XmlWriter writer, string? text, LayoutComponent style, TableLayoutCell? cell)
    {
        writer.WriteStartElement("w", "p", WordNamespace);
        writer.WriteStartElement("w", "pPr", WordNamespace);
        TextHorizontalAlignment alignment = cell?.HorizontalAlignment ?? (style.Content as TextLayoutContent)?.HorizontalAlignment ?? TextHorizontalAlignment.Left;
        if (cell is null && style.Content is TextLayoutContent { IsCellular: false } options)
        {
            // 使用布局的字号倍率而非Word字体度量自动行距；单位为二十分之一磅。
            double line = Math.Round((options.FixedLineHeight > 0 ? LayoutUnitConverter.MillimetersToPoints(options.FixedLineHeight)
                : Math.Max(1, style.FontSize ?? 10) * (options.LineHeight > 0 ? options.LineHeight : 1.2)) * 20);
            if (!double.IsFinite(line) || line > int.MaxValue)
                throw new InvalidOperationException("DOCX文本行高超出支持范围。");
            writer.WriteStartElement("w", "spacing", WordNamespace);
            writer.WriteAttributeString("w", "before", WordNamespace, "0");
            writer.WriteAttributeString("w", "after", WordNamespace, "0");
            writer.WriteAttributeString("w", "line", WordNamespace, Math.Max(1, line).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("w", "lineRule", WordNamespace, "exact");
            writer.WriteEndElement();
        }
        writer.WriteStartElement("w", "jc", WordNamespace);
        writer.WriteAttributeString("w", "val", WordNamespace, alignment switch { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "right", _ => "left" });
        writer.WriteEndElement();
        writer.WriteEndElement();
        string[] lines = SplitTextLines(text ?? string.Empty);
        for (int index = 0; index < lines.Length; index++)
        {
            if (index > 0) WriteBreakRun(writer);
            WriteRun(writer, lines[index], style, cell);
        }
        writer.WriteEndElement();
    }

    /// <summary>普通文本和 RTF 共用属性写入顺序，遵守字体、粗斜体、颜色、字号、下划线的架构序列。</summary>
    private static void WriteRunProperties(XmlWriter writer, RunStyle style)
    {
        writer.WriteStartElement("w", "rPr", WordNamespace);
        if (!string.IsNullOrWhiteSpace(style.FontFamily))
        {
            writer.WriteStartElement("w", "rFonts", WordNamespace);
            writer.WriteAttributeString("w", "ascii", WordNamespace, style.FontFamily);
            writer.WriteAttributeString("w", "eastAsia", WordNamespace, style.FontFamily);
            writer.WriteEndElement();
        }
        if (style.Bold) writer.WriteElementString("w", "b", WordNamespace, string.Empty);
        if (style.Italic) writer.WriteElementString("w", "i", WordNamespace, string.Empty);
        string? color = NormalizeColor(style.Foreground);
        if (color is not null) Property("color", color);
        Property("sz", Math.Max(2, Math.Round(style.FontSize * 2)).ToString(CultureInfo.InvariantCulture));
        if (style.Underline) Property("u", "single");
        if (NormalizeColor(style.Background) is string background)
        {
            writer.WriteStartElement("w", "shd", WordNamespace);
            writer.WriteAttributeString("w", "val", WordNamespace, "clear");
            writer.WriteAttributeString("w", "color", WordNamespace, "auto");
            writer.WriteAttributeString("w", "fill", WordNamespace, background);
            writer.WriteEndElement();
        }
        writer.WriteEndElement();

        void Property(string name, string value)
        {
            writer.WriteStartElement("w", name, WordNamespace);
            writer.WriteAttributeString("w", "val", WordNamespace, value);
            writer.WriteEndElement();
        }
    }

    /// <summary>字符片段已合成的最终样式，隔离普通文本与 RTF 的继承规则。</summary>
    private sealed record RunStyle(string? FontFamily, double FontSize, string? Foreground, bool Bold, bool Italic, bool Underline, string? Background = null);

    private static void WriteRun(XmlWriter writer, string text, LayoutComponent style, TableLayoutCell? cell)
    {
        writer.WriteStartElement("w", "r", WordNamespace);
        WriteRunProperties(writer, new(cell?.FontFamily ?? style.FontFamily, cell?.FontSize ?? style.FontSize ?? 10,
            cell?.Foreground ?? style.Foreground, cell?.Bold ?? style.Bold, cell?.Italic ?? style.Italic, false));
        WriteRunText(writer, text);
        writer.WriteEndElement();
    }

    /// <summary>把结构化 RTF Run 写入同一可编辑 Word 段落，并保留字符级样式和换行。</summary>
    private static void WriteRichTextParagraph(XmlWriter writer, IReadOnlyList<RichTextLayoutRun> runs, LayoutComponent style)
    {
        writer.WriteStartElement("w", "p", WordNamespace);
        writer.WriteStartElement("w", "pPr", WordNamespace);
        writer.WriteStartElement("w", "jc", WordNamespace);
        writer.WriteAttributeString("w", "val", WordNamespace, "left");
        writer.WriteEndElement();
        writer.WriteEndElement();
        foreach (RichTextLayoutRun run in runs)
        {
            string[] lines = SplitTextLines(run.Text);
            for (int index = 0; index < lines.Length; index++)
            {
                if (index > 0) WriteBreakRun(writer);
                if (lines[index].Length > 0) WriteRichTextRun(writer, lines[index], run, style);
            }
        }
        writer.WriteEndElement();
    }

    /// <summary>写入单个 RTF 字符样式片段；未声明的属性继承组件最终样式。</summary>
    private static void WriteRichTextRun(XmlWriter writer, string text, RichTextLayoutRun run, LayoutComponent style)
    {
        writer.WriteStartElement("w", "r", WordNamespace);
        WriteRunProperties(writer, new(string.IsNullOrWhiteSpace(run.FontFamily) ? style.FontFamily : run.FontFamily,
            run.FontSize ?? style.FontSize ?? 10, run.Foreground ?? style.Foreground, run.Bold || style.Bold, run.Italic || style.Italic, run.Underline, run.Background));
        WriteRunText(writer, text);
        writer.WriteEndElement();
    }

    /// <summary>统一识别 Windows、Unix 和旧式回车换行，连续及末尾空行不能丢失。</summary>
    private static string[] SplitTextLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    /// <summary>普通文本、表格和 RTF 共用字符输出；制表符必须使用原生 w:tab，不写进 w:t 等待客户端猜测。</summary>
    private static void WriteRunText(XmlWriter writer, string text)
    {
        string[] tabParts = text.Split('\t');
        for (int index = 0; index < tabParts.Length; index++)
        {
            if (index > 0) writer.WriteElementString("w", "tab", WordNamespace, string.Empty);
            if (tabParts[index].Length == 0 && text.Length > 0) continue;
            writer.WriteStartElement("w", "t", WordNamespace);
            writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
            writer.WriteString(tabParts[index]);
            writer.WriteEndElement();
        }
    }

    /// <summary>写入合法的 WordprocessingML 换行 Run，避免把 w:br 直接放在段落下。</summary>
    private static void WriteBreakRun(XmlWriter writer)
    {
        writer.WriteStartElement("w", "r", WordNamespace);
        writer.WriteElementString("w", "br", WordNamespace, string.Empty);
        writer.WriteEndElement();
    }

    private static void WriteTable(XmlWriter writer, TableLayoutContent table, LayoutComponent style)
    {
        IReadOnlyList<double> columnWidths = table.ResolveColumnWidths(style.Bounds.Width);
        writer.WriteStartElement("w", "tbl", WordNamespace);
        writer.WriteStartElement("w", "tblPr", WordNamespace);
        WriteTablePosition(writer, style.Bounds);
        writer.WriteStartElement("w", "tblW", WordNamespace);
        writer.WriteAttributeString("w", "w", WordNamespace, Math.Max(1, ToTwips(style.Bounds.Width)).ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("w", "type", WordNamespace, "dxa");
        writer.WriteEndElement();
        WriteBorders(writer, ReportBorderLines.All, style.BorderColor, style.BorderWidth, "tblBorders");
        // 列宽已经由布局引擎确定，禁止 Word 根据内容重新分配列宽。
        writer.WriteStartElement("w", "tblLayout", WordNamespace);
        writer.WriteAttributeString("w", "type", WordNamespace, "fixed");
        writer.WriteEndElement();
        writer.WriteEndElement();
        if (columnWidths.Count > 0)
        {
            writer.WriteStartElement("w", "tblGrid", WordNamespace);
            foreach (double width in columnWidths)
            {
                writer.WriteStartElement("w", "gridCol", WordNamespace);
                writer.WriteAttributeString("w", "w", WordNamespace, Math.Max(1, ToTwips(width)).ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        Dictionary<(int Row, int Column), TableLayoutCell> starts = [];
        Dictionary<(int Row, int Column), (TableLayoutCell Cell, int Offset)> continuations = [];
        HashSet<(int Row, int Column)> occupied = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            int columnIndex = 0;
            foreach (TableLayoutCell cell in table.Rows[rowIndex].Cells)
            {
                while (occupied.Contains((rowIndex, columnIndex))) columnIndex++;
                int columnSpan = Math.Max(1, cell.ColumnSpan);
                int rowSpan = Math.Max(1, cell.RowSpan);
                starts[(rowIndex, columnIndex)] = cell;
                for (int rowOffset = 1; rowOffset < rowSpan; rowOffset++) continuations[(rowIndex + rowOffset, columnIndex)] = (cell, rowOffset);
                for (int rowOffset = 0; rowOffset < rowSpan; rowOffset++)
                {
                    for (int columnOffset = 0; columnOffset < columnSpan; columnOffset++)
                    {
                        occupied.Add((rowIndex + rowOffset, columnIndex + columnOffset));
                    }
                }
                columnIndex += columnSpan;
            }
        }

        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            writer.WriteStartElement("w", "tr", WordNamespace);
            double rowHeight = table.Rows[rowIndex].Height;
            WriteExactRowHeight(writer, rowHeight, table.RepeatHeader && table.IsHeaderRow(rowIndex));
            int columnIndex = 0;
            while (columnIndex < columnWidths.Count)
            {
                if (starts.TryGetValue((rowIndex, columnIndex), out TableLayoutCell? cell))
                {
                    WriteTableCell(writer, cell, style, columnWidths, columnIndex, mergeRowOffset: 0);
                    columnIndex += Math.Max(1, cell.ColumnSpan);
                }
                else if (continuations.TryGetValue((rowIndex, columnIndex), out var continuation))
                {
                    WriteTableCell(writer, continuation.Cell, style, columnWidths, columnIndex, continuation.Offset);
                    columnIndex += Math.Max(1, continuation.Cell.ColumnSpan);
                }
                else
                {
                    WriteTableCell(writer, new TableLayoutCell(), style, columnWidths, columnIndex, mergeRowOffset: 0);
                    columnIndex++;
                }
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    /// <summary>以页面为锚点保留表格的绝对位置，不叠加 Word 正文页边距或前置段落高度。</summary>
    private static void WriteTablePosition(XmlWriter writer, LayoutRectangle bounds)
    {
        writer.WriteStartElement("w", "tblpPr", WordNamespace);
        writer.WriteAttributeString("w", "horzAnchor", WordNamespace, "page");
        writer.WriteAttributeString("w", "vertAnchor", WordNamespace, "page");
        writer.WriteAttributeString("w", "tblpX", WordNamespace, ToTwips(bounds.Left).ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("w", "tblpY", WordNamespace, ToTwips(bounds.Top).ToString(CultureInfo.InvariantCulture));
        foreach (string side in new[] { "leftFromText", "rightFromText", "topFromText", "bottomFromText" })
            writer.WriteAttributeString("w", side, WordNamespace, "0");
        writer.WriteEndElement();
    }

    /// <summary>写入普通表格格或纵向合并延续格，保证 Word 表格网格在复杂表头中保持完整。</summary>
    private static void WriteTableCell(XmlWriter writer, TableLayoutCell cell, LayoutComponent style, IReadOnlyList<double> columnWidths, int columnIndex, int mergeRowOffset)
    {
        bool isVerticalContinuation = mergeRowOffset > 0;
        int columnSpan = Math.Max(1, cell.ColumnSpan);
        int rowSpan = Math.Max(1, cell.RowSpan);
        writer.WriteStartElement("w", "tc", WordNamespace);
        writer.WriteStartElement("w", "tcPr", WordNamespace);
        writer.WriteStartElement("w", "tcW", WordNamespace);
        double cellWidth = columnWidths.Skip(columnIndex).Take(columnSpan).Sum();
        writer.WriteAttributeString("w", "w", WordNamespace, Math.Max(1, ToTwips(cellWidth)).ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("w", "type", WordNamespace, "dxa");
        writer.WriteEndElement();
        if (columnSpan > 1)
        {
            writer.WriteStartElement("w", "gridSpan", WordNamespace);
            writer.WriteAttributeString("w", "val", WordNamespace, columnSpan.ToString(CultureInfo.InvariantCulture));
            writer.WriteEndElement();
        }
        if (rowSpan > 1)
        {
            writer.WriteStartElement("w", "vMerge", WordNamespace);
            writer.WriteAttributeString("w", "val", WordNamespace, isVerticalContinuation ? "continue" : "restart");
            writer.WriteEndElement();
        }
        // 合并区域只有首段有上边、末段有下边，内部接缝显式无框，左右边贯穿各段。
        ReportBorderLines borders = cell.BorderLines ?? ReportBorderLines.All;
        if (mergeRowOffset > 0) borders &= ~ReportBorderLines.Top;
        if (mergeRowOffset < rowSpan - 1) borders &= ~ReportBorderLines.Bottom;
        WriteTableCellBorders(writer, style, cell, borders);
        string? background = NormalizeColor(cell.Background ?? style.Background);
        if (background is not null)
        {
            writer.WriteStartElement("w", "shd", WordNamespace); writer.WriteAttributeString("w", "val", WordNamespace, "clear");
            writer.WriteAttributeString("w", "fill", WordNamespace, background);
            writer.WriteEndElement();
        }
        if (!cell.WordWrap) writer.WriteElementString("w", "noWrap", WordNamespace, string.Empty);
        if (cell.Padding is { } padding)
        {
            var copy = ReportPaddingGeometry.Copy(padding)!;
            writer.WriteStartElement("w", "tcMar", WordNamespace);
            foreach (var (edge, value) in new[] { ("top", copy.Top), ("left", copy.Left), ("bottom", copy.Bottom), ("right", copy.Right) })
            {
                if (value > int.MaxValue * 25.4 / 1440) throw new ReportRenderingException("DOCX单元格留白超出可表示的twip范围。");
                writer.WriteStartElement("w", edge, WordNamespace);
                writer.WriteAttributeString("w", "w", WordNamespace, ToTwips(value).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("w", "type", WordNamespace, "dxa"); writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        // 垂直对齐属于单元格属性而不是段落对齐；合并延续格也沿用源格设置。
        writer.WriteStartElement("w", "vAlign", WordNamespace);
        writer.WriteAttributeString("w", "val", WordNamespace, cell.VerticalAlignment switch
        {
            TextVerticalAlignment.Center => "center",
            TextVerticalAlignment.Bottom => "bottom",
            _ => "top",
        });
        writer.WriteEndElement();
        writer.WriteEndElement();
        WriteParagraph(writer, isVerticalContinuation ? string.Empty : cell.Text, style, cell);
        writer.WriteEndElement();
    }

    private static void WriteSectionBreakParagraph(XmlWriter writer, ReportLayoutPage page)
    {
        writer.WriteStartElement("w", "p", WordNamespace);
        writer.WriteStartElement("w", "pPr", WordNamespace);
        WriteSectionProperties(writer, page, includeType: true);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteSectionProperties(XmlWriter writer, ReportLayoutPage? page, bool includeType = false)
    {
        writer.WriteStartElement("w", "sectPr", WordNamespace);
        if (includeType)
        {
            writer.WriteStartElement("w", "type", WordNamespace);
            writer.WriteAttributeString("w", "val", WordNamespace, "nextPage");
            writer.WriteEndElement();
        }
        writer.WriteStartElement("w", "pgSz", WordNamespace);
        writer.WriteAttributeString("w", "w", WordNamespace, ToTwips(page?.Width ?? 210).ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("w", "h", WordNamespace, ToTwips(page?.Height ?? 297).ToString(CultureInfo.InvariantCulture));
        if ((page?.Width ?? 210) > (page?.Height ?? 297)) writer.WriteAttributeString("w", "orient", WordNamespace, "landscape");
        writer.WriteEndElement();
        writer.WriteStartElement("w", "pgMar", WordNamespace);
        foreach (string side in new[] { "top", "right", "bottom", "left" }) writer.WriteAttributeString("w", side, WordNamespace, "720");
        writer.WriteAttributeString("w", "header", WordNamespace, "360");
        writer.WriteAttributeString("w", "footer", WordNamespace, "360");
        writer.WriteAttributeString("w", "gutter", WordNamespace, "0");
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static int ToTwips(double millimeters) => (int)Math.Round(Math.Max(0, millimeters) * 1440d / 25.4d);

    /// <summary>将毫米转换为 DrawingML 使用的 EMU，并确保尺寸至少为一个单位。</summary>
    private static long ToEnglishMetricUnits(double millimeters) => Math.Max(1, (long)Math.Round(Math.Max(0, millimeters) * 36000d));

    /// <summary>将页面坐标毫米值转换为 EMU；页面原点保持为零。</summary>
    private static long ToPositionEnglishMetricUnits(double millimeters) => (long)Math.Round(Math.Max(0, millimeters) * 36000d);

    /// <summary>按文档输出顺序加载图片或编码条码；无效内容留给组件文本降级处理。</summary>
    private static IReadOnlyList<DocxImage> CollectImages(IEnumerable<LayoutComponent> components)
    {
        List<DocxImage> images = [];
        foreach (LayoutComponent component in components.Where(component => component.Content is PictureLayoutContent or BarcodeLayoutContent or ChartLayoutContent))
        {
            byte[] content;
            string extension;
            if (component.Content is PictureLayoutContent picture)
            {
                string effectiveSource = PictureImageProcessor.ApplyTransparentColor(picture.Source, picture.TransparentColor);
                if (!TryLoadImage(effectiveSource, out content, out extension)) continue;
            }
            else if (component.Content is BarcodeLayoutContent barcode)
            {
                if (!BarcodePngEncoder.TryEncode(barcode, out content)) continue;
                extension = "png";
            }
            else if (component.Content is ChartLayoutContent chart)
            {
                if (!ChartPngEncoder.TryEncode(chart, component.Bounds.Width, component.Bounds.Height, out content)) continue;
                extension = "png";
            }
            else continue;
            int id = images.Count + 1;
            images.Add(new DocxImage(id, $"rId{id + 1}", extension, content, component));
        }
        return images;
    }

    /// <summary>把各页容器树展开为同一批稳定布局实例，供媒体收集和正文写入共享引用。</summary>
    private static IReadOnlyList<PreparedDocxPage> PreparePages(ReportLayoutDocument document) => document.Pages.Select(page =>
        new PreparedDocxPage(page, page.Bands.SelectMany(band => band.Components)
            .SelectMany(component => FlattenComponent(component, 0, 0)).ToList())).ToList();

    /// <summary>递归把容器相对坐标转换为页面绝对坐标；隐藏容器会连同全部后代一起跳过。</summary>
    private static IEnumerable<LayoutComponent> FlattenComponent(LayoutComponent source, double offsetLeft, double offsetTop)
    {
        if (!source.IsVisible) yield break;
        LayoutComponent absolute = CloneAt(source, offsetLeft + source.Bounds.Left, offsetTop + source.Bounds.Top);
        if (source.Content is not SubreportLayoutContent { ExpandedComponents.Count: > 0 }) yield return absolute;
        foreach (LayoutComponent child in source.GetChildren())
        {
            foreach (LayoutComponent descendant in FlattenComponent(child, absolute.Bounds.Left, absolute.Bounds.Top)) yield return descendant;
        }
    }

    /// <summary>复制布局组件并替换页面绝对坐标，保留输出所需的全部计算后样式。</summary>
    private static LayoutComponent CloneAt(LayoutComponent source, double left, double top) => new()
    {
        SourceName = source.SourceName,
        ComponentKind = source.ComponentKind,
        Bounds = source.Bounds with { Left = left, Top = top },
        Content = source.Content,
        IsVisible = source.IsVisible,
        CanBreak = source.CanBreak,
        GrowToBottom = source.GrowToBottom,
        Foreground = source.Foreground,
        Background = source.Background,
        FontSize = source.FontSize,
        FontFamily = source.FontFamily,
        BorderLines = source.BorderLines,
        BorderColor = source.BorderColor,
        BorderWidth = source.BorderWidth,
        FormatString = source.FormatString,
        Bold = source.Bold,
        Italic = source.Italic,
    };

    /// <summary>保存单页定义及展开后的稳定组件实例。</summary>
    private sealed record PreparedDocxPage(ReportLayoutPage Page, IReadOnlyList<LayoutComponent> Components);

    /// <summary>加载 Data URL、裸 Base64 或本地文件图片，并通过文件签名限制为 PNG/JPEG。</summary>
    private static bool TryLoadImage(string source, out byte[] content, out string extension)
    {
        content = []; extension = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(source)) return false;
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = source.IndexOf(',');
                if (comma < 0 || !source[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)) return false;
                content = Convert.FromBase64String(source[(comma + 1)..]);
            }
            else if (File.Exists(source)) content = File.ReadAllBytes(source);
            else content = Convert.FromBase64String(source);

            extension = DetectImageExtension(content) ?? string.Empty;
            return extension.Length > 0;
        }
        catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException)
        {
            content = [];
            extension = string.Empty;
            return false;
        }
    }

    /// <summary>根据魔数识别 Word 原生支持的 PNG/JPEG，避免把任意 Base64 写入媒体部件。</summary>
    private static string? DetectImageExtension(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 8 && content[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "png";
        return content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF ? "jpg" : null;
    }

    private static string? NormalizeColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string color = value.Trim().TrimStart('#');
        if (color.Length == 8) color = color[2..];
        return Regex.IsMatch(color, "^[0-9A-Fa-f]{6}$") ? color.ToUpperInvariant() : null;
    }

    /// <summary>描述已加载的 DOCX 图片、关系标识及其源布局组件。</summary>
    private sealed record DocxImage(int Id, string RelationshipId, string Extension, byte[] Content, LayoutComponent Component);
}
