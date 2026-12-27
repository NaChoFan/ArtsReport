using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel;

/// <summary>
/// 负责生成最小、标准且不依赖本机 Office 的 XLSX Open XML 包。
/// </summary>
internal static partial class XlsxWorkbookWriter
{
    private const string SpreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>
    /// 将布局文档写入内存工作簿。
    /// </summary>
    public static byte[] Write(ReportLayoutDocument document, CancellationToken cancellationToken, XlsxExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new();
        int sheetCount = Math.Max(1, document.Pages.Count);
        IReadOnlyDictionary<int, XlsxFreezePaneOptions>? frozenPanes = SnapshotWorksheetFrozenPanes(options, sheetCount, cancellationToken);
        var tabColors = SnapshotWorksheetTabColors(options, sheetCount, cancellationToken);
        if (!options.RichTextAsDrawing && document.Pages.SelectMany(page => XlsxLayoutGrid.GetObjects(page))
            .Any(item => item.Component.Content is RichTextLayoutContent rich && RichTextPlainTextConverter.HasRtfCharacterBackground(rich)))
            throw new ReportRenderingException("XLSX单元格富文本暂不支持字符底色/高亮；请显式选择富文本框模式（RichTextAsDrawing），或使用PDF、PNG、HTML、DOCX。");
        if (!Enum.IsDefined(options.CellPaddingMode)) throw new ArgumentOutOfRangeException(nameof(options), "XLSX留白输出策略无效。");
        if (options.CellPaddingMode == XlsxCellPaddingMode.Reject && document.Pages.SelectMany(page => XlsxLayoutGrid.GetObjects(page))
            .Any(item => item.Component.Content is TableLayoutContent table && table.Rows.SelectMany(row => row.Cells).Any(cell => cell.Padding is not null)))
            throw new ReportRenderingException("XLSX原生单元格无法直接表达四边毫米Padding；请显式选择DrawingOverlay快照模式或使用PDF、HTML、DOCX。");
        using MemoryStream output = new();
        using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            HashSet<int> drawingSheets = GetDrawingSheetNumbers(document, options);
            Dictionary<int, int> chartCounts = GetChartCounts(document);
            WriteContentTypes(archive, sheetCount, drawingSheets, chartCounts);
            WritePackageRelationships(archive);
            WriteWorkbook(archive, sheetCount);
            WriteWorkbookRelationships(archive, sheetCount);
            WorkbookStyleCatalog styleCatalog = WorkbookStyleCatalog.Create(document);
            WriteStyles(archive, styleCatalog);

            for (int index = 0; index < sheetCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReportLayoutPage? page = index < document.Pages.Count ? document.Pages[index] : null;
                XlsxFreezePaneOptions? frozenPane = null;
                frozenPanes?.TryGetValue(index + 1, out frozenPane);
                string? tabColor = tabColors.DefaultColor;
                if (tabColors.Overrides is not null && tabColors.Overrides.TryGetValue(index + 1, out string? overrideColor))
                    tabColor = overrideColor;
                XlsxWorksheetSettings settings = new(
                    frozenPane is null ? options.FrozenRowCount : frozenPane.FrozenRowCount,
                    frozenPane is null ? options.FrozenColumnCount : frozenPane.FrozenColumnCount, tabColor);
                WriteWorksheet(archive, index + 1, page, styleCatalog, options, settings);
            }
        }

        return output.ToArray();
    }

    /// <summary>按统一布局网格生成一个完整工作表，应用已校验的逐表冻结和颜色策略并保留原数据、绘图及打印设置。</summary>
    /// <param name="archive">本次内存工作簿ZIP。</param>
    /// <param name="sheetNumber">一基输出序号，用于部件及关系名称。</param>
    /// <param name="page">当前布局页；null为无页面文档的兜底工作表。</param>
    /// <param name="styleCatalog">当前工作簿的唯一样式目录。</param>
    /// <param name="options">本次公式、绘图、留白及打印统一策略。</param>
    /// <param name="settings">已解析的当前表视图设置，不重读调用方逐表字典。</param>
    private static void WriteWorksheet(ZipArchive archive, int sheetNumber, ReportLayoutPage? page, WorkbookStyleCatalog styleCatalog, XlsxExportOptions options, XlsxWorksheetSettings settings)
    {
        bool allowFormulas = options.AllowFormulas;
        WorksheetBuffer buffer = new();
        XlsxLayoutGrid grid = new(page);
        HashSet<XlsxLayoutGrid.PlacedObject> overlappingTexts = XlsxLayoutGrid.FindDrawingTexts(grid.Objects, options.RichTextAsDrawing);
        foreach (XlsxLayoutGrid.PlacedObject item in grid.Objects)
        {
            int row = grid.Row(item.Bounds.Top), column = grid.Column(item.Bounds.Left);
            if (options.RichTextAsDrawing && IsDrawingRichText(item.Component))
            {
                buffer.AddDrawingShape(new(row, column, item.Bounds.Width, item.Bounds.Height, ShapeKind.Rectangle,
                    item.Component.Background, item.Component.BorderColor, item.Component.BorderWidth, item.Component));
                continue;
            }
            // 内嵌对象必须位于父格的绘图层，不能覆盖父格原值或在同一区域二次合并。
            if (item.Component.IsTableCellComponent || overlappingTexts.Contains(item))
            {
                var overlay = item.Component.IsTableCellComponent ? XlsxLayoutGrid.CellOverlay(item.Component) : item.Component;
                buffer.AddDrawingShape(new(row, column, item.Bounds.Width, item.Bounds.Height, ShapeKind.Rectangle,
                    overlay.Background, overlay.BorderColor, overlay.BorderWidth, overlay));
                continue;
            }
            if (item.Component.Content is TableLayoutContent table)
            {
                if (row == 1 && table.Rows.Count > 1)
                    buffer.FrozenRowCount = Math.Max(buffer.FrozenRowCount,
                        grid.Row(item.Bounds.Top + table.Rows.Take(Math.Clamp(table.HeaderRowCount, 0, table.Rows.Count))
                            .Sum(header => XlsxLayoutGrid.ResolveRowHeight(header.Height))) - 1);
                foreach (XlsxLayoutGrid.PlacedCell cell in XlsxLayoutGrid.GetTableCells(table, item.Bounds))
                {
                    WorksheetCellRange range = GetCellRange(grid, cell.Bounds);
                    // 合并格只有左上角拥有值，外沿格各自拥有对应边线；不能把全框仅写在锚点上。
                    foreach ((int edgeRow, int edgeColumn) in range.Perimeter())
                    {
                        bool anchor = edgeRow == range.FirstRow && edgeColumn == range.FirstColumn;
                        ReportBorderLines edges = (cell.Cell.BorderLines ?? ReportBorderLines.All) & range.Edges(edgeRow, edgeColumn);
                        buffer.SetCell(edgeRow, edgeColumn, anchor
                            ? ResolveWorksheetValue(new WorksheetValue(cell.Cell.Text, cell.Cell.NumericValue, cell.Cell.DateTimeValue, cell.Cell.PreserveText) { TimeSpanValue = cell.Cell.TimeSpanValue }, cell.Cell.FormatString)
                            : new WorksheetValue(string.Empty, PreserveText: true),
                            styleCatalog.GetTableStyleIndex(item.Component, cell.Cell, cell.IsHeader, edges));
                    }
                    MergeBounds(cell.Bounds);
                    if (cell.Cell.Padding is not null)
                        AddPaddedCellOverlay(buffer, item.Component, cell, range);
                }
            }
            else if (item.Component.Content is TextLayoutContent { IsCellular: true } text)
            {
                foreach (CellularTextLayoutCell cell in text.Cells)
                {
                    LayoutRectangle bounds = XlsxLayoutGrid.Offset(cell.Bounds, item.Bounds.Left, item.Bounds.Top);
                    buffer.SetCell(grid.Row(bounds.Top), grid.Column(bounds.Left), new WorksheetValue(cell.Text, PreserveText: true), styleCatalog.GetCellularStyleIndex(item.Component));
                    ApplyCellPerimeter(bounds, ReportBorderLines.All, edges => styleCatalog.GetCellularStyleIndex(item.Component, edges));
                    MergeBounds(bounds);
                }
            }
            else if (item.Component.Content is ZipCodeLayoutContent zip)
            {
                for (int index = 0; index < zip.Segments.Count; index++)
                {
                    LayoutRectangle bounds = XlsxLayoutGrid.Offset(zip.Segments[index], item.Bounds.Left, item.Bounds.Top);
                    buffer.SetCell(grid.Row(bounds.Top), grid.Column(bounds.Left), index < zip.Text.Length ? zip.Text[index].ToString() : string.Empty,
                        zip.Strokes.Any(stroke => stroke.Kind == ZipCodeStrokeKind.Grid) ? 2 : 0);
                    MergeBounds(bounds);
                }
            }
            else
            {
                AppendComponent(buffer, item.Component, row, column, styleCatalog);
                if (item.Component.Content is TextLayoutContent or RichTextLayoutContent or CheckBoxLayoutContent && item.Component.BorderLines != ReportBorderLines.None)
                {
                    ApplyCellPerimeter(item.Bounds, item.Component.BorderLines, edges => styleCatalog.GetStyleIndex(item.Component, edges));
                }
                if (item.Component.Content is TextLayoutContent or RichTextLayoutContent or CheckBoxLayoutContent) MergeBounds(item.Bounds);
            }
        }
        // 布局模式下列宽/行高由几何边界决定，不能再被文字长度自动撑开。
        for (int index = 0; index + 1 < grid.Columns.Count; index++)
        {
            // Normal 样式固定为 Calibri 11，OOXML 示例数字宽为 7px（96dpi）。
            // 先量化累计边界再相减，避免每列单独取整导致整页宽度误差持续累积。
            double pixels = Math.Max(1, Math.Round(grid.Columns[index + 1] / 25.4 * 96) - Math.Round(grid.Columns[index] / 25.4 * 96));
            buffer.ColumnWidths[index + 1] = Math.Truncate(pixels / 7 * 256) / 256;
        }
        for (int index = 0; index + 1 < grid.Rows.Count; index++)
            buffer.EnsureRowHeight(index + 1, grid.Rows[index + 1] - grid.Rows[index]);

        void MergeBounds(LayoutRectangle bounds)
        {
            WorksheetCellRange range = GetCellRange(grid, bounds);
            if (range.LastRow > range.FirstRow || range.LastColumn > range.FirstColumn)
                buffer.Merge(range.FirstRow, range.FirstColumn, range.LastRow, range.LastColumn);
        }

        // 所有非表格文字共用同一外沿提交，锚点只换样式，保留RTF Run和原始值。
        void ApplyCellPerimeter(LayoutRectangle bounds, ReportBorderLines lines, Func<ReportBorderLines, int> getStyleIndex)
        {
            WorksheetCellRange range = GetCellRange(grid, bounds);
            foreach ((int edgeRow, int edgeColumn) in range.Perimeter())
            {
                int index = getStyleIndex(lines & range.Edges(edgeRow, edgeColumn));
                if (edgeRow == range.FirstRow && edgeColumn == range.FirstColumn)
                    buffer.Cells[(edgeRow, edgeColumn)] = buffer.Cells[(edgeRow, edgeColumn)] with { StyleIndex = index };
                else buffer.SetCell(edgeRow, edgeColumn, string.Empty, index);
            }
        }

        using XmlWriter writer = CreateXmlWriter(archive, $"xl/worksheets/sheet{sheetNumber}.xml");
        writer.WriteStartDocument();
        writer.WriteStartElement("worksheet", SpreadsheetNamespace);
        writer.WriteAttributeString("xmlns", "r", null, RelationshipNamespace);
        writer.WriteStartElement("sheetPr");
        if (settings.TabColor is not null)
        {
            writer.WriteStartElement("tabColor");
            writer.WriteAttributeString("rgb", settings.TabColor);
            writer.WriteEndElement();
        }
        writer.WriteStartElement("pageSetUpPr");
        writer.WriteAttributeString("fitToPage", options.FitToPage ? "1" : "0");
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteStartElement("dimension");
        writer.WriteAttributeString("ref", buffer.GetDimension());
        writer.WriteEndElement();
        writer.WriteStartElement("sheetViews");
        writer.WriteStartElement("sheetView");
        writer.WriteAttributeString("workbookViewId", "0");
        WriteFrozenPane(writer, buffer.FrozenRowCount, (settings.FrozenRowCount, settings.FrozenColumnCount));
        writer.WriteEndElement();
        writer.WriteEndElement();
        WriteColumns(writer, buffer);
        writer.WriteStartElement("sheetData");
        ILookup<int, WorksheetCell> cellsByRow = buffer.Cells.Values.ToLookup(cell => cell.Row);
        foreach (int rowNumber in cellsByRow.Select(group => group.Key).Union(buffer.RowHeights.Keys).OrderBy(row => row))
        {
            writer.WriteStartElement("row");
            writer.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture));
            if (buffer.RowHeights.TryGetValue(rowNumber, out double height))
            {
                writer.WriteAttributeString("ht", height.ToString("0.######", CultureInfo.InvariantCulture));
                writer.WriteAttributeString("customHeight", "1");
            }
            foreach (WorksheetCell cell in cellsByRow[rowNumber].OrderBy(cell => cell.Column))
            {
                WriteCell(writer, cell, allowFormulas);
            }

            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        if (buffer.MergedRanges.Count > 0)
        {
            writer.WriteStartElement("mergeCells");
            writer.WriteAttributeString("count", buffer.MergedRanges.Count.ToString(CultureInfo.InvariantCulture));
            foreach (string range in buffer.MergedRanges)
            {
                writer.WriteStartElement("mergeCell");
                writer.WriteAttributeString("ref", range);
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        writer.WriteStartElement("printOptions");
        writer.WriteAttributeString("horizontalCentered", "0");
        writer.WriteEndElement();
        writer.WriteStartElement("pageMargins");
        // 布局网格从页面原点开始，已包含模板页边距；打印设置再加边距会造成二次位移。
        foreach (string side in new[] { "left", "right", "top", "bottom", "header", "footer" })
            writer.WriteAttributeString(side, "0");
        writer.WriteEndElement();
        byte[]? printerSettings = XlsxPageSettings.Write(writer, page, options.FitToPage);
        if (buffer.Images.Count > 0 || buffer.Charts.Count > 0 || buffer.Shapes.Count > 0)
        {
            writer.WriteStartElement("drawing");
            writer.WriteAttributeString("r", "id", RelationshipNamespace, "rId1");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndDocument();
        writer.Close();
        if (printerSettings is not null)
        {
            using Stream settingsStream = archive.CreateEntry($"xl/printerSettings/printerSettings{sheetNumber}.bin").Open();
            settingsStream.Write(printerSettings);
        }
        if (buffer.Drawings.Count > 0 || printerSettings is not null)
        {
            using XmlWriter relationships = CreateXmlWriter(archive, $"xl/worksheets/_rels/sheet{sheetNumber}.xml.rels");
            relationships.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
            if (buffer.Drawings.Count > 0) WriteRelationship(relationships, "rId1", RelationshipNamespace + "/drawing", $"../drawings/drawing{sheetNumber}.xml");
            if (printerSettings is not null) WriteRelationship(relationships, "rId2", RelationshipNamespace + "/printerSettings", $"../printerSettings/printerSettings{sheetNumber}.bin");
            relationships.WriteEndElement();
        }
        if (buffer.Drawings.Count > 0) WriteWorksheetDrawing(archive, sheetNumber, buffer);
    }

    private static void AppendComponent(WorksheetBuffer buffer, LayoutComponent component, int row, int column, WorkbookStyleCatalog styleCatalog)
    {
        switch (component.Content)
        {
            case TextLayoutContent text:
                buffer.SetCell(row, column, ResolveWorksheetValue(new WorksheetValue(text.Text, text.NumericValue, text.DateTimeValue, text.PreserveText) { TimeSpanValue = text.TimeSpanValue }, component.FormatString), styleCatalog.GetStyleIndex(component));
                break;
            case PictureLayoutContent picture:
                if (!buffer.TryAddImage(row, column, component.Bounds.Width, component.Bounds.Height, picture) && picture.ShowErrorImage)
                    buffer.SetCell(row, column, string.IsNullOrWhiteSpace(picture.Source) ? "▧ 图片" : $"▧ {picture.Source}");
                break;
            case BarcodeLayoutContent barcode:
                if (!buffer.TryAddBarcode(row, column, component.Bounds.Width, component.Bounds.Height, barcode)) buffer.SetCell(row, column, $"[条码] {barcode.DiagnosticMessage ?? barcode.Value}");
                break;
            case ChartLayoutContent chart:
                if (!buffer.TryAddChart(row, column, component.Bounds.Width, component.Bounds.Height, chart)) buffer.SetCell(row, column, $"[图表] {chart.DiagnosticMessage ?? chart.Title}");
                break;
            case SubreportLayoutContent subreport:
                buffer.SetCell(row, column, $"[子报表] {subreport.TemplateReference}");
                break;
            case ShapeLayoutContent shape:
                buffer.AddShape(row, column, component.Bounds.Width, component.Bounds.Height, shape);
                break;
            case LineLayoutContent:
                buffer.SetCell(row, column, "[直线]");
                break;
            case CheckBoxLayoutContent checkBox:
                buffer.SetCell(row, column, $"{CheckBoxSymbolFormatter.GetSymbol(checkBox)} {checkBox.Text}", styleCatalog.GetStyleIndex(component));
                break;
            case RichTextLayoutContent richText:
                if (richText.IsRtf && richText.ConvertRichText)
                {
                    buffer.SetRichTextCell(row, column, RichTextPlainTextConverter.GetRtfDisplayRuns(richText), component, styleCatalog.GetStyleIndex(component));
                }
                else
                {
                    buffer.SetCell(row, column, RichTextPlainTextConverter.ToPlainText(richText), styleIndex: styleCatalog.GetStyleIndex(component));
                }
                break;
            default:
                buffer.SetCell(row, column, component.SourceName);
                break;
        }
    }


    /// <summary>写入工作表共用的 Drawing、图片/图表关系以及关联媒体和 Chart 部件。</summary>
    private static void WriteWorksheetDrawing(ZipArchive archive, int sheetNumber, WorksheetBuffer buffer)
    {
        IReadOnlyList<WorksheetImage> images = buffer.Images;
        IReadOnlyList<WorksheetChart> charts = buffer.Charts;
        const string xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        const string a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        const string c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        using (XmlWriter writer = CreateXmlWriter(archive, $"xl/drawings/drawing{sheetNumber}.xml"))
        {
            writer.WriteStartElement("xdr", "wsDr", xdr);
            writer.WriteAttributeString("xmlns", "a", null, a);
            writer.WriteAttributeString("xmlns", "c", null, c);
            writer.WriteAttributeString("xmlns", "r", null, RelationshipNamespace);
            // 锚点 XML 顺序决定前后层次，不能按媒体类型重新分组；关系编号仍按各部件目录独立生成。
            for (int index = 0; index < buffer.Drawings.Count; index++)
            {
                DrawingEntry entry = buffer.Drawings[index];
                switch (entry.Kind)
                {
                    case DrawingKind.Image:
                        WriteImageAnchor(writer, xdr, a, images[entry.Index], index + 1, entry.Index + 1);
                        break;
                    case DrawingKind.Chart:
                        WriteChartAnchor(writer, xdr, a, c, charts[entry.Index], index + 1, images.Count + entry.Index + 1);
                        break;
                    case DrawingKind.Shape:
                        WriteShapeAnchor(writer, xdr, a, buffer.Shapes[entry.Index], index + 1);
                        break;
                }
            }
            writer.WriteEndElement();
        }
        using (XmlWriter relationships = CreateXmlWriter(archive, $"xl/drawings/_rels/drawing{sheetNumber}.xml.rels"))
        {
            relationships.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
            for (int index = 0; index < images.Count; index++) WriteRelationship(relationships, $"rId{index + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", $"../media/image{sheetNumber}_{index + 1}.{images[index].Extension}");
            for (int index = 0; index < charts.Count; index++) WriteRelationship(relationships, $"rId{images.Count + index + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart", $"../charts/chart{sheetNumber}_{index + 1}.xml");
            relationships.WriteEndElement();
        }
        for (int index = 0; index < images.Count; index++)
        {
            ZipArchiveEntry media = archive.CreateEntry($"xl/media/image{sheetNumber}_{index + 1}.{images[index].Extension}", CompressionLevel.Optimal);
            using Stream stream = media.Open(); stream.Write(images[index].Content);
        }
        for (int index = 0; index < charts.Count; index++) WriteChartPart(archive, sheetNumber, index + 1, charts[index]);
    }

    private static void WriteImageAnchor(XmlWriter writer, string xdr, string a, WorksheetImage image, int objectId, int relationshipId)
    {
        writer.WriteStartElement("xdr", "oneCellAnchor", xdr);
        writer.WriteStartElement("xdr", "from", xdr); WriteDrawingPosition(writer, xdr, image.Column - 1, image.Row - 1, image.OffsetX, image.OffsetY); writer.WriteEndElement();
        WriteDrawingExtent(writer, xdr, image.Width, image.Height);
        writer.WriteStartElement("xdr", "pic", xdr);
        writer.WriteStartElement("xdr", "nvPicPr", xdr);
        writer.WriteStartElement("xdr", "cNvPr", xdr); writer.WriteAttributeString("id", objectId.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("name", $"图片 {objectId}"); writer.WriteEndElement();
        writer.WriteStartElement("xdr", "cNvPicPr", xdr); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("xdr", "blipFill", xdr);
        writer.WriteStartElement("a", "blip", a); writer.WriteAttributeString("r", "embed", RelationshipNamespace, $"rId{relationshipId}");
        if (image.Grayscale) writer.WriteElementString("a", "grayscl", a, string.Empty);
        if (image.Transparency > 0)
        {
            writer.WriteStartElement("a", "alphaModFix", a); writer.WriteAttributeString("amt", Math.Round((1 - image.Transparency) * 100000).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement();
        }
        writer.WriteEndElement();
        if (image.Tile) { writer.WriteStartElement("a", "tile", a); writer.WriteAttributeString("algn", "tl"); writer.WriteEndElement(); }
        else { writer.WriteStartElement("a", "stretch", a); writer.WriteStartElement("a", "fillRect", a); writer.WriteEndElement(); writer.WriteEndElement(); }
        writer.WriteEndElement();
        writer.WriteStartElement("xdr", "spPr", xdr);
        writer.WriteStartElement("a", "xfrm", a); if (image.Angle != 0) writer.WriteAttributeString("rot", (image.Angle * 60000L).ToString(CultureInfo.InvariantCulture));
        writer.WriteStartElement("a", "off", a); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement();
        writer.WriteStartElement("a", "ext", a); writer.WriteAttributeString("cx", ToEnglishMetricUnits(image.Width).ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", ToEnglishMetricUnits(image.Height).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("a", "prstGeom", a); writer.WriteAttributeString("prst", GetPicturePresetGeometry(image.Shape)); writer.WriteStartElement("a", "avLst", a); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteStartElement("xdr", "clientData", xdr); writer.WriteEndElement(); writer.WriteEndElement();
    }

    private static void WriteChartAnchor(XmlWriter writer, string xdr, string a, string c, WorksheetChart chart, int objectId, int relationshipId)
    {
        writer.WriteStartElement("xdr", "oneCellAnchor", xdr);
        writer.WriteStartElement("xdr", "from", xdr); WriteDrawingPosition(writer, xdr, chart.Column - 1, chart.Row - 1); writer.WriteEndElement();
        WriteDrawingExtent(writer, xdr, chart.Width, chart.Height);
        writer.WriteStartElement("xdr", "graphicFrame", xdr); writer.WriteAttributeString("macro", string.Empty);
        writer.WriteStartElement("xdr", "nvGraphicFramePr", xdr);
        writer.WriteStartElement("xdr", "cNvPr", xdr); writer.WriteAttributeString("id", objectId.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("name", $"图表 {objectId}"); writer.WriteEndElement();
        writer.WriteStartElement("xdr", "cNvGraphicFramePr", xdr); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("xdr", "xfrm", xdr); writer.WriteStartElement("a", "off", a); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement(); writer.WriteStartElement("a", "ext", a); writer.WriteAttributeString("cx", "0"); writer.WriteAttributeString("cy", "0"); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("a", "graphic", a); writer.WriteStartElement("a", "graphicData", a); writer.WriteAttributeString("uri", c);
        writer.WriteStartElement("c", "chart", c); writer.WriteAttributeString("r", "id", RelationshipNamespace, $"rId{relationshipId}"); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteStartElement("xdr", "clientData", xdr); writer.WriteEndElement(); writer.WriteEndElement();
    }

    private static void WriteDrawingExtent(XmlWriter writer, string xdr, double widthMm, double heightMm)
    {
        writer.WriteStartElement("xdr", "ext", xdr);
        writer.WriteAttributeString("cx", ToEnglishMetricUnits(widthMm).ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("cy", ToEnglishMetricUnits(heightMm).ToString(CultureInfo.InvariantCulture));
        writer.WriteEndElement();
    }

    /// <summary>毫米转 EMU，零偏移必须仍为零；单位转换不能承担放大图形的布局策略。</summary>
    private static long ToEnglishMetricUnits(double millimeters) => (long)Math.Round(Math.Max(0, millimeters) * 36000, MidpointRounding.AwayFromZero);
    /// <summary>写入包含内联分类和值缓存的 Open XML Chart 部件，不依赖隐藏工作表区域。</summary>
    private static void WriteChartPart(ZipArchive archive, int sheetNumber, int chartNumber, WorksheetChart chart)
    {
        const string c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        const string a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        using XmlWriter writer = CreateXmlWriter(archive, $"xl/charts/chart{sheetNumber}_{chartNumber}.xml");
        writer.WriteStartElement("c", "chartSpace", c); writer.WriteAttributeString("xmlns", "a", null, a);
        WriteChartProperty(writer, c, "lang", "zh-CN");
        writer.WriteStartElement("c", "chart", c);
        WriteChartTitle(writer, c, a, chart.Title);
        writer.WriteStartElement("c", "plotArea", c); writer.WriteStartElement("c", "layout", c); writer.WriteEndElement();
        WriteChartType(writer, c, chart);
        if (chart.Kind is ChartKind.Bar or ChartKind.Line) WriteChartAxes(writer, c, a, chart);
        writer.WriteEndElement();
        if (chart.ShowLegend)
        {
            writer.WriteStartElement("c", "legend", c); WriteChartProperty(writer, c, "legendPos", MapLegendPosition(chart.LegendPosition)); WriteChartProperty(writer, c, "overlay", "0"); writer.WriteEndElement();
        }
        WriteChartProperty(writer, c, "plotVisOnly", "1"); WriteChartProperty(writer, c, "dispBlanksAs", "gap");
        writer.WriteEndElement(); writer.WriteEndElement();
    }

    private static void WriteChartTitle(XmlWriter writer, string c, string a, string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        writer.WriteStartElement("c", "title", c); writer.WriteStartElement("c", "tx", c); writer.WriteStartElement("c", "rich", c);
        writer.WriteStartElement("a", "bodyPr", a); writer.WriteEndElement(); writer.WriteStartElement("a", "lstStyle", a); writer.WriteEndElement(); writer.WriteStartElement("a", "p", a);
        writer.WriteStartElement("a", "r", a); writer.WriteStartElement("a", "rPr", a); writer.WriteAttributeString("lang", "zh-CN"); writer.WriteEndElement(); writer.WriteElementString("a", "t", a, title); writer.WriteEndElement();
        writer.WriteStartElement("a", "endParaRPr", a); writer.WriteAttributeString("lang", "zh-CN"); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteEndElement(); WriteChartProperty(writer, c, "overlay", "0"); writer.WriteEndElement();
    }

    private static void WriteChartType(XmlWriter writer, string c, WorksheetChart chart)
    {
        if (chart.Kind == ChartKind.Pie)
        {
            WriteChartTypeGroup(writer, c, chart, ChartKind.Pie, chart.Series.Take(1).Select((series, index) => (Series: series, Index: index)).ToArray());
            return;
        }
        (ChartLayoutSeries Series, int Index)[] indexed = chart.Series.Select((series, index) => (series, index)).ToArray();
        foreach (ChartKind kind in new[] { ChartKind.Bar, ChartKind.Line })
        {
            (ChartLayoutSeries Series, int Index)[] group = indexed.Where(item => GetSeriesKind(item.Series, chart.Kind) == kind).ToArray();
            if (group.Length > 0) WriteChartTypeGroup(writer, c, chart, kind, group);
        }
    }

    /// <summary>写入同类型系列组；多个柱线组共享同一对坐标轴，形成原生组合图表。</summary>
    private static void WriteChartTypeGroup(XmlWriter writer, string c, WorksheetChart chart, ChartKind kind, IReadOnlyList<(ChartLayoutSeries Series, int Index)> series)
    {
        string elementName = kind switch { ChartKind.Line => "lineChart", ChartKind.Pie => "pieChart", _ => "barChart" };
        writer.WriteStartElement("c", elementName, c);
        if (kind == ChartKind.Bar) { WriteChartProperty(writer, c, "barDir", "col"); WriteChartProperty(writer, c, "grouping", "clustered"); }
        else if (kind == ChartKind.Line) WriteChartProperty(writer, c, "grouping", "standard");
        WriteChartProperty(writer, c, "varyColors", kind == ChartKind.Pie ? "1" : "0");
        foreach ((ChartLayoutSeries item, int index) in series) WriteChartSeries(writer, c, item, index);
        if (kind == ChartKind.Line) { WriteChartProperty(writer, c, "marker", "1"); WriteChartProperty(writer, c, "smooth", "0"); }
        if (kind == ChartKind.Pie) WriteChartProperty(writer, c, "firstSliceAng", "0");
        else { WriteChartProperty(writer, c, "axId", "123456"); WriteChartProperty(writer, c, "axId", "654321"); }
        writer.WriteEndElement();
    }

    /// <summary>返回系列覆盖类型；饼图不能与笛卡尔系列混合，继续使用图表根类型。</summary>
    private static ChartKind GetSeriesKind(ChartLayoutSeries series, ChartKind chartKind) => series.Kind is ChartKind.Bar or ChartKind.Line ? series.Kind.Value : chartKind;

    private static void WriteChartSeries(XmlWriter writer, string c, ChartLayoutSeries series, int seriesIndex)
    {
        writer.WriteStartElement("c", "ser", c); WriteChartProperty(writer, c, "idx", seriesIndex.ToString(CultureInfo.InvariantCulture)); WriteChartProperty(writer, c, "order", seriesIndex.ToString(CultureInfo.InvariantCulture));
        writer.WriteStartElement("c", "tx", c); writer.WriteElementString("c", "v", c, string.IsNullOrWhiteSpace(series.Name) ? $"系列 {seriesIndex + 1}" : series.Name); writer.WriteEndElement();
        if (!string.IsNullOrWhiteSpace(series.Color))
        {
            writer.WriteStartElement("c", "spPr", c); writer.WriteStartElement("a", "solidFill", "http://schemas.openxmlformats.org/drawingml/2006/main"); writer.WriteStartElement("a", "srgbClr", "http://schemas.openxmlformats.org/drawingml/2006/main"); writer.WriteAttributeString("val", NormalizeRgbColor(series.Color)); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        }
        if (!string.IsNullOrWhiteSpace(series.MarkerStyle) && !string.Equals(series.MarkerStyle, "None", StringComparison.OrdinalIgnoreCase))
        {
            writer.WriteStartElement("c", "marker", c);
            WriteChartProperty(writer, c, "symbol", MapChartMarkerStyle(series.MarkerStyle));
            WriteChartProperty(writer, c, "size", "5");
            writer.WriteEndElement();
        }
        writer.WriteStartElement("c", "cat", c); writer.WriteStartElement("c", "strLit", c); WriteChartProperty(writer, c, "ptCount", series.Points.Count.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < series.Points.Count; index++)
        {
            writer.WriteStartElement("c", "pt", c); writer.WriteAttributeString("idx", index.ToString(CultureInfo.InvariantCulture)); writer.WriteElementString("c", "v", c, series.Points[index].Category); writer.WriteEndElement();
        }
        writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("c", "val", c); writer.WriteStartElement("c", "numLit", c); writer.WriteElementString("c", "formatCode", c, "General"); WriteChartProperty(writer, c, "ptCount", series.Points.Count.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < series.Points.Count; index++)
        {
            writer.WriteStartElement("c", "pt", c); writer.WriteAttributeString("idx", index.ToString(CultureInfo.InvariantCulture)); writer.WriteElementString("c", "v", c, series.Points[index].Value.ToString("R", CultureInfo.InvariantCulture)); writer.WriteEndElement();
        }
        writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
    }

    /// <summary>把 FastReport 标记名称映射为 Open XML Chart 允许的符号名称。</summary>
    private static string MapChartMarkerStyle(string markerStyle) => markerStyle.Trim().ToLowerInvariant() switch
    {
        "square" => "square",
        "diamond" => "diamond",
        "triangle" => "triangle",
        "plus" => "plus",
        "cross" => "x",
        "star" => "star",
        _ => "circle",
    };

    /// <summary>将颜色转换为 DrawingML 接受的六位 RGB。</summary>
    private static string NormalizeRgbColor(string color)
    {
        string value = color.Trim().TrimStart('#');
        return value.Length switch
        {
            6 => value.ToUpperInvariant(),
            8 => value[2..].ToUpperInvariant(),
            _ => "000000"
        };
    }
    private static void WriteChartAxes(XmlWriter writer, string c, string a, WorksheetChart chart)
    {
        writer.WriteStartElement("c", "catAx", c);
        WriteChartProperty(writer, c, "axId", "123456"); WriteChartScaling(writer, c); WriteChartProperty(writer, c, "delete", "0"); WriteChartProperty(writer, c, "axPos", "b");
        WriteChartTitle(writer, c, a, chart.CategoryAxisTitle ?? string.Empty);
        WriteChartProperty(writer, c, "tickLblPos", "nextTo"); WriteChartProperty(writer, c, "crossAx", "654321"); WriteChartProperty(writer, c, "crosses", "autoZero"); WriteChartProperty(writer, c, "auto", "1"); WriteChartProperty(writer, c, "lblAlgn", "ctr"); WriteChartProperty(writer, c, "lblOffset", "100");
        writer.WriteEndElement();

        writer.WriteStartElement("c", "valAx", c);
        WriteChartProperty(writer, c, "axId", "654321"); WriteChartScaling(writer, c, chart.ValueAxisMinimum, chart.ValueAxisMaximum); WriteChartProperty(writer, c, "delete", "0"); WriteChartProperty(writer, c, "axPos", "l");
        WriteChartTitle(writer, c, a, chart.ValueAxisTitle ?? string.Empty);
        if (chart.ShowMajorGridLines) { writer.WriteStartElement("c", "majorGridlines", c); writer.WriteEndElement(); }
        if (chart.ShowMinorGridLines) { writer.WriteStartElement("c", "minorGridlines", c); writer.WriteEndElement(); }
        string numberFormat = string.IsNullOrWhiteSpace(chart.ValueAxisNumberFormat) ? "General" : chart.ValueAxisNumberFormat;
        writer.WriteStartElement("c", "numFmt", c); writer.WriteAttributeString("formatCode", numberFormat); writer.WriteAttributeString("sourceLinked", string.IsNullOrWhiteSpace(chart.ValueAxisNumberFormat) ? "1" : "0"); writer.WriteEndElement();
        if (chart.ValueAxisMajorUnit is > 0) WriteChartProperty(writer, c, "majorUnit", chart.ValueAxisMajorUnit.Value.ToString("R", CultureInfo.InvariantCulture));
        if (chart.ValueAxisMinorUnit is > 0) WriteChartProperty(writer, c, "minorUnit", chart.ValueAxisMinorUnit.Value.ToString("R", CultureInfo.InvariantCulture));
        WriteChartProperty(writer, c, "tickLblPos", "nextTo"); WriteChartProperty(writer, c, "crossAx", "123456"); WriteChartProperty(writer, c, "crosses", "autoZero"); WriteChartProperty(writer, c, "crossBetween", "between");
        writer.WriteEndElement();
    }

    /// <summary>把 ShapeObject 写成 Excel 中可继续编辑的 DrawingML 形状。</summary>
    private static void WriteShapeAnchor(XmlWriter writer, string xdr, string a, WorksheetShape shape, int objectId)
    {
        if (shape.TextComponent is not null)
        {
            WriteTextAnchor(writer, shape, objectId);
            return;
        }
        writer.WriteStartElement("xdr", "oneCellAnchor", xdr);
        writer.WriteStartElement("xdr", "from", xdr); WriteDrawingPosition(writer, xdr, shape.Column - 1, shape.Row - 1); writer.WriteEndElement();
        WriteDrawingExtent(writer, xdr, shape.Width, shape.Height);
        writer.WriteStartElement("xdr", "sp", xdr); writer.WriteAttributeString("macro", string.Empty);
        writer.WriteStartElement("xdr", "nvSpPr", xdr);
        writer.WriteStartElement("xdr", "cNvPr", xdr); writer.WriteAttributeString("id", objectId.ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("name", $"形状 {objectId}"); writer.WriteEndElement();
        writer.WriteStartElement("xdr", "cNvSpPr", xdr); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteStartElement("xdr", "spPr", xdr);
        writer.WriteStartElement("a", "xfrm", a); writer.WriteStartElement("a", "off", a); writer.WriteAttributeString("x", "0"); writer.WriteAttributeString("y", "0"); writer.WriteEndElement(); writer.WriteStartElement("a", "ext", a); writer.WriteAttributeString("cx", ToEnglishMetricUnits(shape.Width).ToString(CultureInfo.InvariantCulture)); writer.WriteAttributeString("cy", ToEnglishMetricUnits(shape.Height).ToString(CultureInfo.InvariantCulture)); writer.WriteEndElement(); writer.WriteEndElement();
        if (shape.Kind is ShapeKind.Polyline or ShapeKind.Polygon)
            OfficeShapeGeometry.Drawing(shape.Kind, shape.Points ?? []).WriteTo(writer);
        else
        {
            writer.WriteStartElement("a", "prstGeom", a); writer.WriteAttributeString("prst", shape.Kind switch { ShapeKind.RoundedRectangle => "roundRect", ShapeKind.Ellipse => "ellipse", ShapeKind.Triangle => "triangle", ShapeKind.Diamond => "diamond", _ => "rect" }); writer.WriteStartElement("a", "avLst", a); writer.WriteEndElement(); writer.WriteEndElement();
        }
        if (string.IsNullOrWhiteSpace(shape.FillColor)) writer.WriteElementString("a", "noFill", a, string.Empty);
        else { writer.WriteStartElement("a", "solidFill", a); writer.WriteStartElement("a", "srgbClr", a); writer.WriteAttributeString("val", NormalizeRgbColor(shape.FillColor)); writer.WriteEndElement(); writer.WriteEndElement(); }
        writer.WriteStartElement("a", "ln", a); writer.WriteAttributeString("w", Math.Max(1, (long)Math.Round(Math.Max(.1, shape.StrokeWidth) * 12700)).ToString(CultureInfo.InvariantCulture)); writer.WriteStartElement("a", "solidFill", a); writer.WriteStartElement("a", "srgbClr", a); writer.WriteAttributeString("val", NormalizeRgbColor(shape.StrokeColor)); writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteEndElement();
        writer.WriteEndElement(); writer.WriteEndElement(); writer.WriteStartElement("xdr", "clientData", xdr); writer.WriteEndElement(); writer.WriteEndElement();
    }

    /// <summary>把图片裁剪形状映射为 XLSX DrawingML 可编辑预设几何。</summary>
    private static string GetPicturePresetGeometry(PictureShape shape) => shape switch
    {
        PictureShape.RoundRectangle => "roundRect",
        PictureShape.Ellipse => "ellipse",
        PictureShape.Triangle => "triangle",
        PictureShape.Diamond => "diamond",
        _ => "rect",
    };

    /// <summary>将统一图例位置映射为 Open XML Chart 的短代码。</summary>
    private static string MapLegendPosition(ChartLegendPosition position) => position switch
    {
        ChartLegendPosition.Left => "l",
        ChartLegendPosition.Top => "t",
        ChartLegendPosition.Bottom => "b",
        ChartLegendPosition.TopRight => "tr",
        _ => "r",
    };
    private static void WriteChartScaling(XmlWriter writer, string c, double? minimum = null, double? maximum = null)
    {
        writer.WriteStartElement("c", "scaling", c);
        WriteChartProperty(writer, c, "orientation", "minMax");
        if (minimum.HasValue) WriteChartProperty(writer, c, "min", minimum.Value.ToString("R", CultureInfo.InvariantCulture));
        if (maximum.HasValue) WriteChartProperty(writer, c, "max", maximum.Value.ToString("R", CultureInfo.InvariantCulture));
        writer.WriteEndElement();
    }

    private static void WriteChartProperty(XmlWriter writer, string c, string name, string value)
    {
        writer.WriteStartElement("c", name, c); writer.WriteAttributeString("val", value); writer.WriteEndElement();
    }
    private static void WriteDrawingPosition(XmlWriter writer, string ns, int column, int row, double offsetX = 0, double offsetY = 0)
    {
        writer.WriteElementString("xdr", "col", ns, column.ToString(CultureInfo.InvariantCulture));
        writer.WriteElementString("xdr", "colOff", ns, ToEnglishMetricUnits(Math.Max(0, offsetX)).ToString(CultureInfo.InvariantCulture));
        writer.WriteElementString("xdr", "row", ns, row.ToString(CultureInfo.InvariantCulture));
        writer.WriteElementString("xdr", "rowOff", ns, ToEnglishMetricUnits(Math.Max(0, offsetY)).ToString(CultureInfo.InvariantCulture));
    }
    private static void WriteCell(XmlWriter writer, WorksheetCell cell, bool allowFormulas)
    {
        writer.WriteStartElement("c");
        writer.WriteAttributeString("r", GetCellReference(cell.Row, cell.Column));
        if (cell.StyleIndex > 0)
        {
            writer.WriteAttributeString("s", cell.StyleIndex.ToString(CultureInfo.InvariantCulture));
        }

        if (cell.RichTextRuns is { Count: > 0 } && cell.RichTextBaseStyle is not null)
        {
            writer.WriteAttributeString("t", "inlineStr");
            writer.WriteStartElement("is");
            foreach (RichTextLayoutRun run in cell.RichTextRuns) WriteRichTextRun(writer, run, cell.RichTextBaseStyle);
            writer.WriteEndElement();
        }
        else if (!cell.Value.PreserveText && cell.Value.NumericValue is double rawNumber)
        {
            if (!double.IsFinite(rawNumber)) throw new InvalidOperationException("Excel单元格原始数值必须是有限值。");
            writer.WriteElementString("v", rawNumber.ToString("R", CultureInfo.InvariantCulture));
        }
        else if (!cell.Value.PreserveText && cell.Value.DateTimeValue is DateTime date && TryGetDateSerial(date, out double serial))
        {
            writer.WriteElementString("v", serial.ToString("R", CultureInfo.InvariantCulture));
        }
        else if (!cell.Value.PreserveText && cell.Value.TimeSpanValue is TimeSpan duration && duration >= TimeSpan.Zero && duration.TotalDays < 2958466)
        {
            writer.WriteElementString("v", duration.TotalDays.ToString("R", CultureInfo.InvariantCulture));
        }
        else if (!cell.Value.PreserveText && cell.Value.DateTimeValue is null && cell.Value.TimeSpanValue is null && allowFormulas && cell.Value.Text.StartsWith("=", StringComparison.Ordinal) && cell.Value.Text.Length > 1)
        {
            writer.WriteElementString("f", cell.Value.Text[1..]);
        }
        else if (!cell.Value.PreserveText && cell.Value.DateTimeValue is null && cell.Value.TimeSpanValue is null && TryGetNumericValue(cell.Value.Text, out string? numericValue))
        {
            writer.WriteElementString("v", numericValue);
        }
        else if (!cell.Value.PreserveText && cell.Value.DateTimeValue is null && cell.Value.TimeSpanValue is null && bool.TryParse(cell.Value.Text, out bool booleanValue))
        {
            writer.WriteAttributeString("t", "b");
            writer.WriteElementString("v", booleanValue ? "1" : "0");
        }
        else
        {
            writer.WriteAttributeString("t", "inlineStr");
            writer.WriteStartElement("is");
            writer.WriteStartElement("t");
            if (cell.Value.Text.Length != cell.Value.Text.Trim().Length)
            {
                writer.WriteAttributeString("xml", "space", null, "preserve");
            }

            writer.WriteString(cell.Value.Text);
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    /// <summary>写入 XLSX inlineStr 的字符级富文本 Run，未声明属性继承组件最终样式。</summary>
    private static void WriteRichTextRun(XmlWriter writer, RichTextLayoutRun run, WorksheetRichTextStyle baseStyle)
    {
        if (run.Text.Length == 0) return;
        writer.WriteStartElement("r");
        writer.WriteStartElement("rPr");
        writer.WriteStartElement("rFont"); writer.WriteAttributeString("val", string.IsNullOrWhiteSpace(run.FontFamily) ? baseStyle.FontFamily : run.FontFamily); writer.WriteEndElement();
        if (run.Bold || baseStyle.Bold) writer.WriteElementString("b", string.Empty);
        if (run.Italic || baseStyle.Italic) writer.WriteElementString("i", string.Empty);
        writer.WriteStartElement("color"); writer.WriteAttributeString("rgb", NormalizeArgb(run.Foreground ?? baseStyle.Foreground)); writer.WriteEndElement();
        writer.WriteStartElement("sz"); writer.WriteAttributeString("val", (run.FontSize ?? baseStyle.FontSize).ToString("0.###", CultureInfo.InvariantCulture)); writer.WriteEndElement();
        if (run.Underline) { writer.WriteStartElement("u"); writer.WriteAttributeString("val", "single"); writer.WriteEndElement(); }
        writer.WriteEndElement();
        writer.WriteStartElement("t");
        writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
        // Excel 对富文本 Run 中的 TAB 显示不稳定，统一写成四空格，避免内容粘连。
        writer.WriteString(run.Text.Replace("\t", "    ", StringComparison.Ordinal));
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    /// <summary>仅将 Excel 能安全表示的文本识别为数值；长编号和高精度小数保留原文。</summary>
    /// <summary>外部调用方直接构造日期布局而未给日期样式时保持显示文字，不能裸写日期序列冒充可见日期。</summary>
    private static WorksheetValue ResolveWorksheetValue(WorksheetValue value, string? format)
        => (value.DateTimeValue is not null || value.TimeSpanValue is not null) && string.IsNullOrWhiteSpace(format) ? value with { PreserveText = true } : value;

    /// <summary>明确采用Excel1900系统，跳过虚构2月29日；不将历史日期或舍入到10000年的值写成无效原生日期。</summary>
    private static bool TryGetDateSerial(DateTime value, out double serial)
    {
        serial = 0;
        if (value.Year < 1900) return false;
        serial = (value - new DateTime(1899, 12, 31)).TotalDays + (value >= new DateTime(1900, 3, 1) ? 1 : 0);
        return serial < 2958466;
    }

    private static bool TryGetNumericValue(string text, out string? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text) || (text.Length > 1 && text[0] == '0' && char.IsDigit(text[1])))
        {
            return false;
        }

        if (!double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out double number) &&
            !double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out number))
        {
            return false;
        }

        // double 能解析成功不等于 Excel 能保存：先按原始尾数计数，不能在浮点舍入后再判断精度。
        int significantDigits = CountSignificantDigits(text);
        if (!double.IsFinite(number) || significantDigits > 15 ||
            (number == 0 && significantDigits > 0) ||
            (number != 0 && Math.Abs(number) < 2.2250738585072014E-308)) return false;

        value = number.ToString("R", CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>忽略符号、分隔符、尾数前导零和指数位数；末尾零保守计入，避免把业务标识转为近似值。</summary>
    private static int CountSignificantDigits(string text)
    {
        int count = 0;
        foreach (char character in text)
        {
            if (character is 'e' or 'E') break;
            if (character is < '0' or > '9') continue;
            if (count == 0 && character == '0') continue;
            count++;
        }
        return count;
    }

    private static void WriteColumns(XmlWriter writer, WorksheetBuffer buffer)
    {
        if (buffer.ColumnWidths.Count == 0)
        {
            return;
        }

        writer.WriteStartElement("cols");
        foreach ((int column, double width) in buffer.ColumnWidths.OrderBy(item => item.Key))
        {
            writer.WriteStartElement("col");
            writer.WriteAttributeString("min", column.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("max", column.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("width", width.ToString("0.########", CultureInfo.InvariantCulture));
            writer.WriteAttributeString("customWidth", "1");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WriteWorkbook(ZipArchive archive, int sheetCount)
    {
        using XmlWriter writer = CreateXmlWriter(archive, "xl/workbook.xml");
        writer.WriteStartDocument();
        writer.WriteStartElement("workbook", SpreadsheetNamespace);
        writer.WriteAttributeString("xmlns", "r", null, RelationshipNamespace);
        writer.WriteStartElement("workbookPr");
        writer.WriteAttributeString("date1904", "0");
        writer.WriteEndElement();
        writer.WriteStartElement("sheets");
        for (int index = 1; index <= sheetCount; index++)
        {
            writer.WriteStartElement("sheet");
            writer.WriteAttributeString("name", $"第 {index} 页");
            writer.WriteAttributeString("sheetId", index.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("r", "id", RelationshipNamespace, $"rId{index}");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteStyles(ZipArchive archive, WorkbookStyleCatalog styleCatalog)
    {
        using XmlWriter writer = CreateXmlWriter(archive, "xl/styles.xml");
        writer.WriteStartDocument();
        writer.WriteStartElement("styleSheet", SpreadsheetNamespace);
        List<string> numberFormats = styleCatalog.Styles.Select(style => style.FormatString).Where(format => !string.IsNullOrWhiteSpace(format)).Select(format => format!).Distinct(StringComparer.Ordinal).ToList();
        if (numberFormats.Count > 0)
        {
            writer.WriteStartElement("numFmts");
            writer.WriteAttributeString("count", numberFormats.Count.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < numberFormats.Count; index++)
            {
                writer.WriteStartElement("numFmt");
                writer.WriteAttributeString("numFmtId", (164 + index).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("formatCode", numberFormats[index]);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        writer.WriteStartElement("fonts");
        writer.WriteAttributeString("count", (2 + styleCatalog.Styles.Count).ToString(CultureInfo.InvariantCulture));
        WriteFont(writer, "Calibri", 11, "#000000", false, false);
        WriteFont(writer, "Calibri", 11, "#000000", true, false);
        foreach (WorkbookCellStyle style in styleCatalog.Styles) WriteFont(writer, style.FontFamily, style.FontSize, style.Foreground, style.Bold, style.Italic);
        writer.WriteEndElement();
        writer.WriteStartElement("fills");
        writer.WriteAttributeString("count", (2 + styleCatalog.Styles.Count).ToString(CultureInfo.InvariantCulture));
        writer.WriteRaw("<fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>");
        foreach (WorkbookCellStyle style in styleCatalog.Styles) WriteFill(writer, style.Background);
        writer.WriteEndElement();
        writer.WriteStartElement("borders");
        writer.WriteAttributeString("count", (2 + styleCatalog.Styles.Count).ToString(CultureInfo.InvariantCulture));
        writer.WriteRaw("<border/><border><left style=\"thin\"/><right style=\"thin\"/><top style=\"thin\"/><bottom style=\"thin\"/><diagonal/></border>");
        foreach (WorkbookCellStyle style in styleCatalog.Styles) WriteBorder(writer, style);
        writer.WriteEndElement();
        writer.WriteRaw("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
        writer.WriteStartElement("cellXfs");
        writer.WriteAttributeString("count", (3 + styleCatalog.Styles.Count).ToString(CultureInfo.InvariantCulture));
        writer.WriteRaw("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\"/><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\"/>");
        for (int index = 0; index < styleCatalog.Styles.Count; index++)
        {
            writer.WriteStartElement("xf");
            int numberFormatIndex = string.IsNullOrWhiteSpace(styleCatalog.Styles[index].FormatString) ? -1 : numberFormats.IndexOf(styleCatalog.Styles[index].FormatString!);
            writer.WriteAttributeString("numFmtId", (numberFormatIndex < 0 ? 0 : 164 + numberFormatIndex).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("fontId", (index + 2).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("fillId", (index + 2).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("borderId", (index + 2).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("xfId", "0");
            writer.WriteAttributeString("applyFont", "1");
            writer.WriteAttributeString("applyFill", "1");
            if (styleCatalog.Styles[index].BorderLines != ReportBorderLines.None) writer.WriteAttributeString("applyBorder", "1");
            if (styleCatalog.Styles[index].WordWrap || styleCatalog.Styles[index].HorizontalAlignment != TextHorizontalAlignment.Left || styleCatalog.Styles[index].VerticalAlignment != TextVerticalAlignment.Top || styleCatalog.Styles[index].TextRotation != 0)
            {
                writer.WriteAttributeString("applyAlignment", "1");
                writer.WriteStartElement("alignment");
                writer.WriteAttributeString("horizontal", styleCatalog.Styles[index].HorizontalAlignment.ToString().ToLowerInvariant());
                writer.WriteAttributeString("vertical", styleCatalog.Styles[index].VerticalAlignment.ToString().ToLowerInvariant());
                writer.WriteAttributeString("wrapText", styleCatalog.Styles[index].WordWrap ? "1" : "0");
                if (styleCatalog.Styles[index].TextRotation != 0) writer.WriteAttributeString("textRotation", styleCatalog.Styles[index].TextRotation.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteRaw("<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>");
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteFont(XmlWriter writer, string fontFamily, double fontSize, string foreground, bool bold, bool italic)
    {
        writer.WriteStartElement("font");
        if (bold) writer.WriteElementString("b", string.Empty);
        if (italic) writer.WriteElementString("i", string.Empty);
        writer.WriteStartElement("sz");
        writer.WriteAttributeString("val", fontSize.ToString("0.##", CultureInfo.InvariantCulture));
        writer.WriteEndElement();
        writer.WriteStartElement("color");
        writer.WriteAttributeString("rgb", NormalizeArgb(foreground));
        writer.WriteEndElement();
        writer.WriteStartElement("name");
        writer.WriteAttributeString("val", string.IsNullOrWhiteSpace(fontFamily) ? "Calibri" : fontFamily);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteFill(XmlWriter writer, string? background)
    {
        writer.WriteStartElement("fill");
        writer.WriteStartElement("patternFill");
        if (string.IsNullOrWhiteSpace(background)) writer.WriteAttributeString("patternType", "none");
        else
        {
            writer.WriteAttributeString("patternType", "solid");
            writer.WriteStartElement("fgColor");
            writer.WriteAttributeString("rgb", NormalizeArgb(background));
            writer.WriteEndElement();
            writer.WriteStartElement("bgColor");
            writer.WriteAttributeString("indexed", "64");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    /// <summary>写入组件的独立四边框样式；无边线的一侧仍保留空节点，满足 Open XML 顺序约束。</summary>
    private static void WriteBorder(XmlWriter writer, WorkbookCellStyle style)
    {
        writer.WriteStartElement("border");
        Side("left", ReportBorderLines.Left, style.LeftBorder); Side("right", ReportBorderLines.Right, style.RightBorder);
        Side("top", ReportBorderLines.Top, style.TopBorder); Side("bottom", ReportBorderLines.Bottom, style.BottomBorder);
        writer.WriteElementString("diagonal", string.Empty);
        writer.WriteEndElement();
        void Side(string name, ReportBorderLines line, ResolvedTableCellBorder? value)
        {
            var border = value ?? new ResolvedTableCellBorder { Visible = true, Color = style.BorderColor, Width = style.BorderWidth };
            WriteBorderSide(writer, name, style.BorderLines.HasFlag(line) && border.Visible, border.Color, border.Width);
        }
    }

    /// <summary>按线宽映射 Excel 细线、中线和粗线，并写入 ARGB 颜色。</summary>
    private static void WriteBorderSide(XmlWriter writer, string side, bool enabled, string color, double width)
    {
        writer.WriteStartElement(side);
        if (enabled)
        {
            writer.WriteAttributeString("style", width >= 2.5 ? "thick" : width >= 1.5 ? "medium" : "thin");
            writer.WriteStartElement("color");
            writer.WriteAttributeString("rgb", NormalizeArgb(color));
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }
    private static string NormalizeArgb(string? color)
    {
        string value = (color ?? string.Empty).Trim().TrimStart('#');
        return value.Length switch
        {
            6 => $"FF{value.ToUpperInvariant()}",
            8 => value.ToUpperInvariant(),
            _ => "FF000000",
        };
    }

    /// <summary>扫描包含可导出图片或图表的工作表编号。</summary>
    private static HashSet<int> GetDrawingSheetNumbers(ReportLayoutDocument document, XlsxExportOptions options)
    {
        HashSet<int> sheets = [];
        for (int index = 0; index < document.Pages.Count; index++)
        {
            bool hasDrawing = XlsxLayoutGrid.GetObjects(document.Pages[index]).Select(item => item.Component).Any(component =>
                component.IsTableCellComponent ||
                options.RichTextAsDrawing && IsDrawingRichText(component) ||
                component.Content is PictureLayoutContent picture && TryLoadImage(picture.Source, out _, out _) ||
                component.Content is BarcodeLayoutContent barcode && BarcodePngEncoder.TryEncode(barcode, out _) ||
                component.Content is ChartLayoutContent chart && CanExportChart(chart) ||
                component.Content is ShapeLayoutContent || component.Content is TableLayoutContent table && table.Rows.SelectMany(row => row.Cells).Any(cell => cell.Padding is not null));
            if (hasDrawing || XlsxLayoutGrid.FindDrawingTexts(XlsxLayoutGrid.GetObjects(document.Pages[index]), options.RichTextAsDrawing).Count > 0) sheets.Add(index + 1);
        }
        return sheets;
    }

    /// <summary>统计每个工作表中的有效图表数量，供内容类型清单稳定编号。</summary>
    private static Dictionary<int, int> GetChartCounts(ReportLayoutDocument document)
    {
        Dictionary<int, int> counts = [];
        for (int index = 0; index < document.Pages.Count; index++)
        {
            int count = XlsxLayoutGrid.GetObjects(document.Pages[index]).Count(item => item.Component.Content is ChartLayoutContent chart && CanExportChart(chart));
            if (count > 0) counts[index + 1] = count;
        }
        return counts;
    }

    /// <summary>判断图表是否具有可写入 Open XML Chart 的有限数值数据点。</summary>
    private static bool CanExportChart(ChartLayoutContent chart) => GetEffectiveLayoutSeries(chart).Any(series => series.Points.Count > 0 && series.Points.All(point => double.IsFinite(point.Value)));

    /// <summary>返回布局多系列，旧布局仅有 Points 时包装为单系列。</summary>
    private static IReadOnlyList<ChartLayoutSeries> GetEffectiveLayoutSeries(ChartLayoutContent chart) => chart.Series.Count > 0
        ? chart.Series
        : chart.Points.Count == 0 ? [] : [new ChartLayoutSeries { Name = chart.Title, Points = chart.Points }];
    private static bool TryLoadImage(string source, out byte[] content, out string extension)
    {
        content = []; extension = "png";
        try
        {
            if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = source.IndexOf(','); if (comma < 0) return false;
                extension = source[..comma].Contains("jpeg", StringComparison.OrdinalIgnoreCase) ? "jpg" : "png";
                content = Convert.FromBase64String(source[(comma + 1)..]); return content.Length > 0;
            }
            if (!File.Exists(source)) return false;
            content = File.ReadAllBytes(source);
            extension = Path.GetExtension(source).Equals(".jpg", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(source).Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ? "jpg" : "png";
            return content.Length > 0;
        }
        catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException) { content = []; return false; }
    }
    private static void WriteContentTypes(ZipArchive archive, int sheetCount, IReadOnlySet<int> drawingSheets, IReadOnlyDictionary<int, int> chartCounts)
    {
        using XmlWriter writer = CreateXmlWriter(archive, "[Content_Types].xml");
        writer.WriteStartDocument();
        writer.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
        WriteContentType(writer, "Default", "Extension", "rels", "application/vnd.openxmlformats-package.relationships+xml");
        WriteContentType(writer, "Default", "Extension", "xml", "application/xml");
        WriteContentType(writer, "Default", "Extension", "png", "image/png");
        WriteContentType(writer, "Default", "Extension", "jpg", "image/jpeg");
        WriteContentType(writer, "Default", "Extension", "bin", "application/vnd.openxmlformats-officedocument.spreadsheetml.printerSettings");
        WriteContentType(writer, "Override", "PartName", "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
        WriteContentType(writer, "Override", "PartName", "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        for (int index = 1; index <= sheetCount; index++)
        {
            WriteContentType(writer, "Override", "PartName", $"/xl/worksheets/sheet{index}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
            if (drawingSheets.Contains(index)) WriteContentType(writer, "Override", "PartName", $"/xl/drawings/drawing{index}.xml", "application/vnd.openxmlformats-officedocument.drawing+xml");
            for (int chartIndex = 1; chartIndex <= chartCounts.GetValueOrDefault(index); chartIndex++) WriteContentType(writer, "Override", "PartName", $"/xl/charts/chart{index}_{chartIndex}.xml", "application/vnd.openxmlformats-officedocument.drawingml.chart+xml");
        }

        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteContentType(XmlWriter writer, string element, string attribute, string value, string contentType)
    {
        writer.WriteStartElement(element);
        writer.WriteAttributeString(attribute, value);
        writer.WriteAttributeString("ContentType", contentType);
        writer.WriteEndElement();
    }

    private static void WritePackageRelationships(ZipArchive archive)
    {
        using XmlWriter writer = CreateXmlWriter(archive, "_rels/.rels");
        writer.WriteStartDocument();
        writer.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
        WriteRelationship(writer, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteWorkbookRelationships(ZipArchive archive, int sheetCount)
    {
        using XmlWriter writer = CreateXmlWriter(archive, "xl/_rels/workbook.xml.rels");
        writer.WriteStartDocument();
        writer.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
        for (int index = 1; index <= sheetCount; index++)
        {
            WriteRelationship(writer, $"rId{index}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{index}.xml");
        }

        WriteRelationship(writer, $"rId{sheetCount + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteRelationship(XmlWriter writer, string id, string type, string target)
    {
        writer.WriteStartElement("Relationship");
        writer.WriteAttributeString("Id", id);
        writer.WriteAttributeString("Type", type);
        writer.WriteAttributeString("Target", target);
        writer.WriteEndElement();
    }

    private static XmlWriter CreateXmlWriter(ZipArchive archive, string path)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        return XmlWriter.Create(entry.Open(), new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = true });
    }

    private static string GetCellReference(int row, int column)
    {
        StringBuilder letters = new();
        int value = column;
        while (value > 0)
        {
            value--;
            letters.Insert(0, (char)('A' + (value % 26)));
            value /= 26;
        }

        return letters.Append(row.ToString(CultureInfo.InvariantCulture)).ToString();
    }


    /// <summary>保存工作簿内去重后的动态单元格样式及其索引。</summary>
    private sealed class WorkbookStyleCatalog
    {
        private readonly Dictionary<WorkbookCellStyle, int> _indices;

        private WorkbookStyleCatalog(IReadOnlyList<WorkbookCellStyle> styles)
        {
            Styles = styles;
            _indices = styles.Select((style, index) => (style, index)).ToDictionary(item => item.style, item => item.index + 3);
        }

        /// <summary>获取按首次出现顺序排列的动态样式。</summary>
        public IReadOnlyList<WorkbookCellStyle> Styles { get; }

        /// <summary>扫描布局文档并建立稳定、去重的样式目录。</summary>
        public static WorkbookStyleCatalog Create(ReportLayoutDocument document)
        {
            List<WorkbookCellStyle> styles = [];
            HashSet<WorkbookCellStyle> seen = [];
            foreach (ReportLayoutPage page in document.Pages)
            {
                XlsxLayoutGrid grid = new(page);
                foreach (XlsxLayoutGrid.PlacedObject item in grid.Objects)
                {
                    LayoutComponent component = item.Component;
                    if (component.Content is TextLayoutContent { IsCellular: true } cellular)
                    {
                        WorkbookCellStyle style = CreateCellularStyle(component);
                        if (seen.Add(style)) styles.Add(style);
                        foreach (CellularTextLayoutCell cell in cellular.Cells)
                            AddEdgeStyles(style, GetCellRange(grid, XlsxLayoutGrid.Offset(cell.Bounds, item.Bounds.Left, item.Bounds.Top)));
                    }
                    else if (component.Content is TextLayoutContent or RichTextLayoutContent or CheckBoxLayoutContent && HasCustomStyle(component))
                    {
                        WorkbookCellStyle style = CreateStyle(component);
                        if (seen.Add(style)) styles.Add(style);
                        if (component.BorderLines != ReportBorderLines.None)
                            AddEdgeStyles(style, GetCellRange(grid, item.Bounds));
                    }
                    else if (component.Content is TableLayoutContent table)
                    {
                        foreach (XlsxLayoutGrid.PlacedCell cell in XlsxLayoutGrid.GetTableCells(table, item.Bounds))
                        {
                            WorkbookCellStyle style = CreateTableStyle(component, cell.Cell, cell.IsHeader);
                            if (seen.Add(style)) styles.Add(style);
                            WorksheetCellRange range = GetCellRange(grid, cell.Bounds);
                            AddEdgeStyles(style, range);
                        }
                    }
                }
            }
            return new WorkbookStyleCatalog(styles);

            void AddEdgeStyles(WorkbookCellStyle style, WorksheetCellRange range)
            {
                // 文本和表格共用代表位置采样，样式准备与区域面积无关。
                foreach (int row in new[] { range.FirstRow, Math.Min(range.FirstRow + 1, range.LastRow), range.LastRow }.Distinct())
                foreach (int column in new[] { range.FirstColumn, Math.Min(range.FirstColumn + 1, range.LastColumn), range.LastColumn }.Distinct())
                {
                    WorkbookCellStyle edgeStyle = style with { BorderLines = style.BorderLines & range.Edges(row, column) };
                    if (seen.Add(edgeStyle)) styles.Add(edgeStyle);
                }
            }
        }
        /// <summary>获取组件对应的cellXfs索引，可按合并外沿覆盖边线；无自定义样式时返回普通样式。</summary>
        public int GetStyleIndex(LayoutComponent component, ReportBorderLines? edges = null)
        {
            if (!HasCustomStyle(component)) return 0;
            WorkbookCellStyle style = CreateStyle(component);
            if (edges is not null) style = style with { BorderLines = edges.Value };
            return _indices.GetValueOrDefault(style, 0);
        }

        /// <summary>获取逐字符格的组件字体、填充及独立全框样式，支持合并外沿边线掩码。</summary>
        public int GetCellularStyleIndex(LayoutComponent component, ReportBorderLines edges = ReportBorderLines.All) =>
            _indices[CreateCellularStyle(component) with { BorderLines = edges }];

        /// <summary>分格文字沿用共享布局的独立全框与双向居中，不套用整体文本旋转或数值格式。</summary>
        private static WorkbookCellStyle CreateCellularStyle(LayoutComponent component) => CreateStyle(component) with
        {
            BorderLines = ReportBorderLines.All, HorizontalAlignment = TextHorizontalAlignment.Center,
            VerticalAlignment = TextVerticalAlignment.Center, TextRotation = 0, WordWrap = false, FormatString = null,
        };

        /// <summary>获取表格样式；无单元格覆盖时仍必须保留表格继承样式和默认换行。</summary>
        public int GetTableStyleIndex(LayoutComponent component, TableLayoutCell cell, bool isHeader, ReportBorderLines? edges = null)
        {
            WorkbookCellStyle style = CreateTableStyle(component, cell, isHeader);
            if (edges is not null) style = style with { BorderLines = edges.Value };
            return _indices.GetValueOrDefault(style, isHeader ? 1 : 2);
        }

        private static WorkbookCellStyle CreateTableStyle(LayoutComponent component, TableLayoutCell cell, bool isHeader) => new(
            string.IsNullOrWhiteSpace(cell.FontFamily) ? string.IsNullOrWhiteSpace(component.FontFamily) ? "Calibri" : component.FontFamily : cell.FontFamily,
            cell.FontSize is > 0 ? cell.FontSize.Value : component.FontSize is > 0 ? component.FontSize.Value : 11,
            string.IsNullOrWhiteSpace(cell.Foreground) ? string.IsNullOrWhiteSpace(component.Foreground) ? "#000000" : component.Foreground : cell.Foreground,
            cell.Background ?? component.Background,
            cell.Bold ?? (component.Bold || isHeader),
            cell.Italic ?? component.Italic,
            cell.FormatString,
            cell.BorderLines ?? ReportBorderLines.All,
            string.IsNullOrWhiteSpace(cell.BorderColor) ? component.BorderColor : cell.BorderColor,
            cell.BorderWidth ?? component.BorderWidth,
            cell.HorizontalAlignment,
            cell.VerticalAlignment,
            0, cell.WordWrap,
            TableCellBorderResolver.Resolve(component, cell, ReportBorderLines.Left), TableCellBorderResolver.Resolve(component, cell, ReportBorderLines.Top),
            TableCellBorderResolver.Resolve(component, cell, ReportBorderLines.Right), TableCellBorderResolver.Resolve(component, cell, ReportBorderLines.Bottom));
        private static bool HasCustomStyle(LayoutComponent component) =>
            component.Content is TextLayoutContent { WordWrap: true } or RichTextLayoutContent ||
            !string.IsNullOrWhiteSpace(component.FontFamily) ||
            component.FontSize is > 0 ||
            !string.IsNullOrWhiteSpace(component.Foreground) ||
            !string.IsNullOrWhiteSpace(component.Background) ||
            component.Bold ||
            component.Italic ||
            !string.IsNullOrWhiteSpace(component.FormatString) ||
            component.BorderLines != ReportBorderLines.None ||
            component.Content is TextLayoutContent { HorizontalAlignment: not TextHorizontalAlignment.Left } ||
            component.Content is TextLayoutContent { VerticalAlignment: not TextVerticalAlignment.Top } ||
            component.Content is TextLayoutContent text && NormalizeTextRotation(text.Angle) != 0;

        private static WorkbookCellStyle CreateStyle(LayoutComponent component)
        {
            TextLayoutContent? text = component.Content as TextLayoutContent;
            return new WorkbookCellStyle(
                string.IsNullOrWhiteSpace(component.FontFamily) ? "Calibri" : component.FontFamily,
                component.FontSize is > 0 ? component.FontSize.Value : 11,
                string.IsNullOrWhiteSpace(component.Foreground) ? "#000000" : component.Foreground,
                component.Background,
                component.Bold,
                component.Italic,
                component.FormatString,
                component.BorderLines,
                string.IsNullOrWhiteSpace(component.BorderColor) ? "#000000" : component.BorderColor,
                component.BorderWidth > 0 ? component.BorderWidth : 1,
                text?.HorizontalAlignment ?? TextHorizontalAlignment.Left,
                text?.VerticalAlignment ?? TextVerticalAlignment.Top,
                text is null ? 0 : NormalizeTextRotation(text.Angle),
                text?.WordWrap ?? true);
        }
    }

    /// <summary>
    /// 将顺时针文本角度转换为 OOXML 的 0-180 编码。
    /// Excel 仅支持顺、逆时针各 90 度；超出范围时收敛到最近的合法角度。
    /// </summary>
    /// <param name="angle">统一模型中的顺时针角度。</param>
    /// <returns>可写入 alignment.textRotation 的整数；无旋转时返回零。</returns>
    private static int NormalizeTextRotation(double angle)
    {
        if (!double.IsFinite(angle)) return 0;
        double normalized = angle % 360;
        if (normalized > 180) normalized -= 360;
        if (normalized < -180) normalized += 360;
        int clockwise = (int)Math.Round(Math.Clamp(normalized, -90, 90), MidpointRounding.AwayFromZero);
        if (clockwise == 0) return 0;
        return clockwise > 0 ? 90 + clockwise : Math.Abs(clockwise);
    }
    /// <summary>描述一个可去重的 XLSX 动态单元格样式。</summary>
    private sealed record WorkbookCellStyle(string FontFamily, double FontSize, string Foreground, string? Background, bool Bold, bool Italic, string? FormatString, ReportBorderLines BorderLines, string BorderColor, double BorderWidth, TextHorizontalAlignment HorizontalAlignment, TextVerticalAlignment VerticalAlignment, int TextRotation, bool WordWrap,
        ResolvedTableCellBorder? LeftBorder = null, ResolvedTableCellBorder? TopBorder = null, ResolvedTableCellBorder? RightBorder = null, ResolvedTableCellBorder? BottomBorder = null);

    /// <summary>将毫米几何映射到原生单元格区域，与合并范围的闭区间定义一致。</summary>
    private static WorksheetCellRange GetCellRange(XlsxLayoutGrid grid, LayoutRectangle bounds)
    {
        int row = grid.Row(bounds.Top), column = grid.Column(bounds.Left);
        return new(row, column, Math.Max(row, grid.Row(bounds.Bottom) - 1), Math.Max(column, grid.Column(bounds.Right) - 1));
    }

    /// <summary>描述闭区间单元格区域，仅遍历外沿；大型合并格不会按面积生成无意义空单元格。</summary>
    private sealed record WorksheetCellRange(int FirstRow, int FirstColumn, int LastRow, int LastColumn)
    {
        /// <summary>获取当前位置拥有的外沿标志；一行或一列的区域同时拥有两条相对边。</summary>
        public ReportBorderLines Edges(int row, int column) =>
            (row == FirstRow ? ReportBorderLines.Top : ReportBorderLines.None) |
            (row == LastRow ? ReportBorderLines.Bottom : ReportBorderLines.None) |
            (column == FirstColumn ? ReportBorderLines.Left : ReportBorderLines.None) |
            (column == LastColumn ? ReportBorderLines.Right : ReportBorderLines.None);

        /// <summary>枚举不重复的外围格，只有锚点写入内容，内部无需额外空格。</summary>
        public IEnumerable<(int Row, int Column)> Perimeter()
        {
            for (int column = FirstColumn; column <= LastColumn; column++)
            {
                yield return (FirstRow, column);
                if (LastRow != FirstRow) yield return (LastRow, column);
            }
            for (int row = FirstRow + 1; row < LastRow; row++)
            {
                yield return (row, FirstColumn);
                if (LastColumn != FirstColumn) yield return (row, LastColumn);
            }
        }
    }

    private sealed class WorksheetBuffer
    {
        public Dictionary<(int Row, int Column), WorksheetCell> Cells { get; } = [];

        /// <summary>保存物理行高度（磅），包括只被合并单元格覆盖而无独立值的行。</summary>
        public Dictionary<int, double> RowHeights { get; } = [];

        /// <summary>把布局毫米转为工作表磅，同一物理行的并列表格取最大高度避免裁切。</summary>
        public void EnsureRowHeight(int row, double millimeters)
        {
            if (!double.IsFinite(millimeters) || millimeters <= 0) return;
            double points = millimeters / 25.4 * 72;
            if (!double.IsFinite(points)) return;
            RowHeights[row] = Math.Max(RowHeights.GetValueOrDefault(row), points);
        }

        public List<string> MergedRanges { get; } = [];

        public Dictionary<int, double> ColumnWidths { get; } = [];

        /// <summary>保存完整逻辑表头对应的物理行数，不能只冻结网格切分后的第一行。</summary>
        public int FrozenRowCount { get; set; }

        public List<WorksheetImage> Images { get; } = [];

        /// <summary>获取当前工作表中待写入 Drawing 的原生图表。</summary>
        public List<WorksheetChart> Charts { get; } = [];

        /// <summary>获取当前工作表中待写入 Drawing 的可编辑形状。</summary>
        public List<WorksheetShape> Shapes { get; } = [];

        /// <summary>按布局叶节点出现顺序登记绘图；索引指向分类部件集合，不充当关系 ID。</summary>
        public List<DrawingEntry> Drawings { get; } = [];

        /// <summary>形状与文本框共享登记入口，防止新增文本框绕过层序清单。</summary>
        public void AddDrawingShape(WorksheetShape shape)
        {
            Drawings.Add(new(DrawingKind.Shape, Shapes.Count));
            Shapes.Add(shape);
        }

        public bool TryAddImage(int row, int column, double width, double height, PictureLayoutContent picture)
        {
            string effectiveSource = PictureImageProcessor.ApplyTransparentColor(picture.Source, picture.TransparentColor);
            if (!TryLoadImage(effectiveSource, out byte[] content, out string extension)) return false;
            Drawings.Add(new(DrawingKind.Image, Images.Count));
            Images.Add(new WorksheetImage(row, column,
                Math.Max(0, width - picture.PaddingLeft - picture.PaddingRight),
                Math.Max(0, height - picture.PaddingTop - picture.PaddingBottom),
                content, extension, picture.PaddingLeft, picture.PaddingTop, picture.Angle,
                picture.Grayscale, Math.Clamp(picture.Transparency, 0, 1), picture.Tile, picture.Shape));
            return true;
        }

        /// <summary>登记不需要 PictureObject 商业效果的内部栅格图片。</summary>
        private void AddPlainImage(int row, int column, double width, double height, byte[] content, string extension)
        {
            Drawings.Add(new(DrawingKind.Image, Images.Count));
            Images.Add(new WorksheetImage(row, column, Math.Max(0, width), Math.Max(0, height), content, extension, 0, 0, 0, false, 0, false, PictureShape.Rectangle));
        }

        /// <summary>将有效条码模块登记为原生 PNG Drawing；无模块时保留文本降级。</summary>
        public bool TryAddBarcode(int row, int column, double width, double height, BarcodeLayoutContent barcode)
        {
            if (!BarcodePngEncoder.TryEncode(barcode, out byte[] content)) return false;
            AddPlainImage(row, column, width, height, content, "png");
            return true;
        }

        /// <summary>在图表数据有效时登记原生 XLSX 图表。</summary>
        public bool TryAddChart(int row, int column, double width, double height, ChartLayoutContent chart)
        {
            if (!CanExportChart(chart)) return false;
            Drawings.Add(new(DrawingKind.Chart, Charts.Count));
            Charts.Add(new WorksheetChart(row, column, Math.Max(0, width), Math.Max(0, height), chart.Title, chart.Kind, GetEffectiveLayoutSeries(chart).ToArray(), chart.ShowLegend, chart.LegendPosition, chart.CategoryAxisTitle, chart.ValueAxisTitle, chart.ShowMajorGridLines, chart.ShowMinorGridLines, chart.ValueAxisMinimum, chart.ValueAxisMaximum, chart.ValueAxisMajorUnit, chart.ValueAxisMinorUnit, chart.ValueAxisNumberFormat));
            return true;
        }
        public void SetCell(int row, int column, string value, int styleIndex = 0, double? numericValue = null)
            => SetCell(row, column, new WorksheetValue(value ?? string.Empty, numericValue), styleIndex);

        /// <summary>单元格登记的唯一实现，显示文本、日期及数值类型不可因样式/边框操作丢失。</summary>
        public void SetCell(int row, int column, WorksheetValue value, int styleIndex = 0)
            => Cells[(row, column)] = new WorksheetCell(row, column, value, styleIndex);

        /// <summary>登记 ShapeObject 的原生 Drawing 几何。</summary>
        public void AddShape(int row, int column, double width, double height, ShapeLayoutContent shape) =>
            AddDrawingShape(new WorksheetShape(row, column, Math.Max(0, width), Math.Max(0, height), shape.Kind, shape.FillColor, shape.StrokeColor, shape.StrokeWidth, Points: shape.Points));

        /// <summary>登记带字符级样式的内联富文本单元格，并保留组件级边框、背景和对齐样式索引。</summary>
        public void SetRichTextCell(int row, int column, IReadOnlyList<RichTextLayoutRun> runs, LayoutComponent component, int styleIndex)
        {
            string value = string.Concat(runs.Select(run => run.Text));
            WorksheetRichTextStyle baseStyle = new(
                string.IsNullOrWhiteSpace(component.FontFamily) ? "Calibri" : component.FontFamily,
                component.FontSize is > 0 ? component.FontSize.Value : 11,
                string.IsNullOrWhiteSpace(component.Foreground) ? "#000000" : component.Foreground,
                component.Bold,
                component.Italic);
            Cells[(row, column)] = new WorksheetCell(row, column, new WorksheetValue(value), styleIndex, runs, baseStyle);
        }

        public void Merge(int startRow, int startColumn, int endRow, int endColumn)
        {
            MergedRanges.Add($"{GetCellReference(startRow, startColumn)}:{GetCellReference(endRow, endColumn)}");
        }

        public string GetDimension()
        {
            // 合并区域只有左上角保存值，尺寸必须同时考虑物理网格，不能因此截掉覆盖的空列/行。
            int maxRow = Math.Max(Cells.Keys.Select(cell => cell.Row).DefaultIfEmpty(1).Max(), RowHeights.Keys.DefaultIfEmpty(1).Max());
            int maxColumn = Math.Max(Cells.Keys.Select(cell => cell.Column).DefaultIfEmpty(1).Max(), ColumnWidths.Keys.DefaultIfEmpty(1).Max());
            if (Cells.Count == 0 && maxRow == 1 && maxColumn == 1) return "A1";
            return $"A1:{GetCellReference(maxRow, maxColumn)}";
        }
    }

    /// <summary>描述 XLSX 原生图片及其 FastReport 视觉属性。</summary>
    private sealed record WorksheetImage(int Row, int Column, double Width, double Height, byte[] Content, string Extension,
        double OffsetX, double OffsetY, int Angle, bool Grayscale, double Transparency, bool Tile, PictureShape Shape);

    /// <summary>描述 Drawing 中一个原生图表的锚点、尺寸和数据。</summary>
    private sealed record WorksheetChart(int Row, int Column, double Width, double Height, string Title, ChartKind Kind, IReadOnlyList<ChartLayoutSeries> Series, bool ShowLegend, ChartLegendPosition LegendPosition, string? CategoryAxisTitle, string? ValueAxisTitle, bool ShowMajorGridLines, bool ShowMinorGridLines, double? ValueAxisMinimum, double? ValueAxisMaximum, double? ValueAxisMajorUnit, double? ValueAxisMinorUnit, string? ValueAxisNumberFormat);

    /// <summary>描述 XLSX 原生可编辑形状。</summary>
    /// <summary>区分绘图部件类别，以稳定查找部件及其关系编号。</summary>
    private enum DrawingKind { Image, Chart, Shape }
    /// <summary>保存绘图层序中的分类索引；与唯一对象 ID 分离。</summary>
    private sealed record DrawingEntry(DrawingKind Kind, int Index);
    private sealed record WorksheetShape(int Row, int Column, double Width, double Height, ShapeKind Kind, string? FillColor, string StrokeColor, double StrokeWidth, LayoutComponent? TextComponent = null, string? SnapshotCellReference = null, IReadOnlyList<ShapePoint>? Points = null);

    /// <summary>描述 XLSX 富文本 Run 未覆盖时使用的组件级字体样式。</summary>
    private sealed record WorksheetRichTextStyle(string FontFamily, double FontSize, string Foreground, bool Bold, bool Italic);

    /// <summary>真实原值和明确文本类型共同进入写出，不根据显示字符伪造日期或业务数字。</summary>
    private sealed record WorksheetValue(string Text, double? NumericValue = null, DateTime? DateTimeValue = null, bool PreserveText = false)
    {
        /// <summary>时间/完整时长独立保存；不能改用取模的Hours或解析显示文字得到天数。</summary>
        internal TimeSpan? TimeSpanValue { get; init; }
    }
    private sealed record WorksheetCell(int Row, int Column, WorksheetValue Value, int StyleIndex, IReadOnlyList<RichTextLayoutRun>? RichTextRuns = null, WorksheetRichTextStyle? RichTextBaseStyle = null);
}
