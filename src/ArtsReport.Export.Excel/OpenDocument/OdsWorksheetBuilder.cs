using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>把准备布局映射为原生ODS内容锚点，统一消费已有几何与样式继承，不重复执行表达式。</summary>
internal static class OdsWorksheetBuilder
{
    /// <summary>构建单页表格和原生图片计划；不支持的绘图及不能忠实表达的重叠内容明确失败。</summary>
    /// <param name="page">已准备页面；null代表空文档兜底表。</param>
    /// <param name="styles">当前工作簿唯一样式目录。</param>
    /// <param name="images">当前工作簿唯一图片目录，跨表复用原始字节。</param>
    /// <param name="number">一基输出工作表序号。</param>
    /// <param name="token">对象、格与范围遍历合作取消。</param>
    /// <returns>独立的工作表内容计划。</returns>
    internal static OdsWorksheet Build(ReportLayoutPage? page, OdsStyleCatalog styles, OdsImageCatalog images, int number, CancellationToken token)
        => Build(page, styles, images, number, allowOverlappingTextBoxes: false, token);

    internal static OdsWorksheet Build(ReportLayoutPage? page, OdsStyleCatalog styles, OdsImageCatalog images, int number, bool allowOverlappingTextBoxes, CancellationToken token)
    {
        // 0保留旧空布局的默认纸张语义；负数和非有限值必须拒绝，不能写入无效ODF长度。
        if (page is not null && (!double.IsFinite(page.Width) || !double.IsFinite(page.Height) || page.Width < 0 || page.Height < 0))
            throw new ReportRenderingException("ODS页面宽高必须为非负有限毫米值，0表示未声明的默认纸张。");
        XlsxLayoutGrid grid = new(page); List<OdsCell> cells = []; List<OdsDrawing> drawings = []; int headerRows = 0;
        foreach (XlsxLayoutGrid.PlacedObject item in grid.Objects)
        {
            token.ThrowIfCancellationRequested();
            // 内嵌对象的父格已经占据网格。它们是模板明确指定的图层，不改变普通对象的重叠检查。
            if (item.Component.IsTableCellComponent)
            {
                var overlay = XlsxLayoutGrid.CellOverlay(item.Component);
                var label = (TextLayoutContent)overlay.Content!;
                drawings.Add(CreateTextBoxDrawing(overlay, item.Bounds, label.Text, styles, number, drawings.Count,
                    label.HorizontalAlignment == TextHorizontalAlignment.Center));
                continue;
            }
            switch (item.Component.Content)
            {
                case PictureLayoutContent picture:
                    OdsImageFrame frame = OdsImageFrame.Create(item.Component, item.Bounds, picture, images);
                    drawings.Add(new(item.Bounds, OdsDrawingWriter.Image(frame, styles, number, drawings.Count)));
                    break;
                case BarcodeLayoutContent barcode:
                    drawings.Add(OdsBarcodeDrawing.Build(item.Component, item.Bounds, barcode, styles, number, drawings.Count, token));
                    break;
                case ChartLayoutContent chart:
                    drawings.Add(OdsChartDrawing.Build(item.Component, item.Bounds, chart, styles, images, number, drawings.Count, token));
                    break;
                case ZipCodeLayoutContent zipCode:
                    drawings.Add(OdsZipCodeDrawing.Build(item.Component, item.Bounds, zipCode, styles, number, drawings.Count, token));
                    break;
                case ShapeLayoutContent shape:
                    drawings.Add(OdsShapeDrawing.Build(item.Component, item.Bounds, shape, styles, number, drawings.Count, token));
                    break;
                case LineLayoutContent line:
                    drawings.Add(OdsLineDrawing.Build(item.Component, item.Bounds, line, styles, number, drawings.Count, token));
                    break;
                case SubreportLayoutContent subreport:
                    if (!string.IsNullOrWhiteSpace(subreport.DiagnosticMessage))
                    {
                        drawings.Add(CreateTextBoxDrawing(item.Component, item.Bounds, subreport.DiagnosticMessage, styles, number, drawings.Count));
                    }
                    break;
                case TableLayoutContent table:
                    if (table.RepeatHeader && grid.Row(item.Bounds.Top) == 1 && table.HeaderRowCount > 0)
                        headerRows = Math.Max(headerRows, grid.Row(item.Bounds.Top + table.Rows.Take(Math.Min(table.HeaderRowCount, table.Rows.Count))
                            .Sum(row => XlsxLayoutGrid.ResolveRowHeight(row.Height))) - 1);
                    foreach (XlsxLayoutGrid.PlacedCell cell in XlsxLayoutGrid.GetTableCells(table, item.Bounds))
                    {
                        token.ThrowIfCancellationRequested();
                        Add(cells, grid, cell.Bounds, new() { Text = cell.Cell.Text, NumericValue = cell.Cell.NumericValue,
                            DateTimeValue = cell.Cell.DateTimeValue, TimeSpanValue = cell.Cell.TimeSpanValue, PreserveText = cell.Cell.PreserveText },
                            styles.Cell(item.Component, cell.Cell), drawings);
                    }
                    break;
                case TextLayoutContent { IsCellular: true } cellular:
                    foreach (CellularTextLayoutCell cell in cellular.Cells)
                        Add(cells, grid, XlsxLayoutGrid.Offset(cell.Bounds, item.Bounds.Left, item.Bounds.Top),
                            new() { Text = cell.Text, PreserveText = true }, styles.Cell(item.Component, cellular: true), drawings);
                    break;
                case TextLayoutContent text:
                    if (allowOverlappingTextBoxes && HasOverlap(item.Bounds, grid, cells, drawings))
                    {
                        drawings.Add(CreateTextBoxDrawing(item.Component, item.Bounds, text.Text, styles, number, drawings.Count));
                    }
                    else
                    {
                        Add(cells, grid, item.Bounds, new() { Text = text.Text, NumericValue = text.NumericValue,
                            DateTimeValue = text.DateTimeValue, TimeSpanValue = text.TimeSpanValue, PreserveText = text.PreserveText }, styles.Cell(item.Component), drawings);
                    }
                    break;
                case RichTextLayoutContent rich:
                    IReadOnlyList<RichTextLayoutRun>? runs = rich.IsRtf && rich.ConvertRichText ? RichTextPlainTextConverter.GetRtfDisplayRuns(rich) : null;
                    string plainText = runs is null ? RichTextPlainTextConverter.ToPlainText(rich) : string.Concat(runs.Select(run => run.Text));
                    if (allowOverlappingTextBoxes && HasOverlap(item.Bounds, grid, cells, drawings))
                    {
                        drawings.Add(CreateTextBoxDrawing(item.Component, item.Bounds, plainText, styles, number, drawings.Count));
                    }
                    else
                    {
                        Add(cells, grid, item.Bounds, new() { Text = plainText, PreserveText = true, Runs = runs }, styles.Cell(item.Component), drawings);
                    }
                    break;
                case CheckBoxLayoutContent check:
                    Add(cells, grid, item.Bounds, new() { Text = CheckBoxSymbolFormatter.GetSymbol(check) + (check.Text.Length > 0 ? " " + check.Text : string.Empty), PreserveText = true }, styles.Cell(item.Component), drawings);
                    break;
                case null:
                    if (item.Component.Background is not null || item.Component.BorderLines != ReportBorderLines.None)
                        Add(cells, grid, item.Bounds, new() { PreserveText = true }, styles.Cell(item.Component), drawings);
                    break;
                default:
                    throw new ReportRenderingException($"ODS原生表格阶段暂未实现组件“{item.Component.SourceName}”的{item.Component.Content.GetType().Name}图层；请使用已有输出格式，不能静默丢弃。");
            }
        }
        OdsCell[] ordered = cells.OrderBy(cell => cell.Range.FirstRow).ThenBy(cell => cell.Range.FirstColumn).ToArray();
        ValidateNoOverlap(ordered, token);
        return new() { Grid = grid, Cells = ordered, Drawings = drawings, HeaderRows = headerRows, Name = $"Page{number}",
            Width = page?.Width > 0 ? page.Width : 210, Height = page?.Height > 0 ? page.Height : 297 };
    }

    private static bool HasOverlap(LayoutRectangle bounds, XlsxLayoutGrid grid, IReadOnlyList<OdsCell> cells, IReadOnlyList<OdsDrawing> drawings)
    {
        if (drawings.Any(drawing => drawing.Overlaps(bounds))) return true;
        int firstRow = grid.Row(bounds.Top), lastRow = Math.Max(firstRow, grid.Row(bounds.Bottom) - 1);
        int firstCol = grid.Column(bounds.Left), lastCol = Math.Max(firstCol, grid.Column(bounds.Right) - 1);
        return cells.Any(cell => cell.Range.FirstRow <= lastRow && firstRow <= cell.Range.LastRow
            && cell.Range.FirstColumn <= lastCol && firstCol <= cell.Range.LastColumn);
    }

    private static OdsDrawing CreateTextBoxDrawing(LayoutComponent component, LayoutRectangle bounds, string text, OdsStyleCatalog styles, int sheet, int order, bool centered = false)
    {
        XElement frame = OdsDrawingWriter.Geometry(OdsNamespaces.Draw + "frame", bounds, styles.BarcodeText(component, centered));
        frame.SetAttributeValue(OdsNamespaces.Draw + "name", $"TextBox{sheet}_{order + 1}");
        frame.SetAttributeValue(OdsNamespaces.Draw + "z-index", order);
        frame.SetAttributeValue(OdsNamespaces.Table + "table-background", "false");
        frame.Add(new XElement(OdsNamespaces.Draw + "text-box", OdsTextWriter.Paragraph(new() { Text = text, PreserveText = true }, styles)));
        return new OdsDrawing(bounds, frame);
    }

    /// <summary>将毫米范围转换为一基闭区间；类型值仅属于左上角锚点。</summary>
    /// <param name="cells">当前计划的锚点集合。</param>
    /// <param name="grid">所有对象共享的毫米网格。</param>
    /// <param name="bounds">实际矩形。</param>
    /// <param name="value">原始值和显示文字。</param>
    /// <param name="style">已经登记的样式名称。</param>
    /// <param name="images">已经出现在当前对象之前的原生图层。</param>
    private static void Add(List<OdsCell> cells, XlsxLayoutGrid grid, LayoutRectangle bounds, OdsCellValue value, string style, IReadOnlyList<OdsDrawing> images)
    {
        if (images.Any(image => image.Overlaps(bounds)))
            throw new ReportRenderingException("ODS绘图之后存在重叠的原生格内容，当前文字绘图层尚未实现，不能颠倒源层序。");
        int row = grid.Row(bounds.Top), column = grid.Column(bounds.Left);
        cells.Add(new(new(row, Math.Max(row, grid.Row(bounds.Bottom) - 1), column, Math.Max(column, grid.Column(bounds.Right) - 1)), value, style));
    }

    /// <summary>以活动行区间检查占用冲突；不把后来的对象覆盖到先前业务值上。</summary>
    /// <param name="cells">按首行排序的锚点。</param>
    /// <param name="token">范围检查合作取消。</param>
    private static void ValidateNoOverlap(IReadOnlyList<OdsCell> cells, CancellationToken token)
    {
        List<OdsCell> active = [];
        foreach (OdsCell cell in cells)
        {
            token.ThrowIfCancellationRequested(); active.RemoveAll(previous => previous.Range.LastRow < cell.Range.FirstRow);
            if (active.Any(previous => previous.Range.FirstColumn <= cell.Range.LastColumn && cell.Range.FirstColumn <= previous.Range.LastColumn))
                throw new ReportRenderingException("ODS存在重叠原生内容区域，当前阶段不能静默覆盖；原生文字/表格到绘图的转换尚待实现。");
            active.Add(cell);
        }
    }
}
