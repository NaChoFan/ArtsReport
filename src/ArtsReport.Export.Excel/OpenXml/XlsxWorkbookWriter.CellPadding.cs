using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Export.Excel;

internal static partial class XlsxWorkbookWriter
{
    /// <summary>原值仍留在原单元格；不透明快照防止同一文字在原生单元格和Drawing中重复显示。</summary>
    private static void AddPaddedCellOverlay(WorksheetBuffer buffer, LayoutComponent component, XlsxLayoutGrid.PlacedCell placed, WorksheetCellRange range)
    {
        var cell = placed.Cell;
        var style = TableCellStyleResolver.Resolve(component, cell);
        var text = (TextLayoutContent)style.Content!;
        var content = ReportPaddingGeometry.ContentBounds(placed.Bounds, text.Padding!, 1);
        text.Text = content.Width > 0 && content.Height > 0 ? cell.Text : string.Empty;
        // 工作表无透明单元格底色；快照须覆盖底层文字，沿用有效底色或白色。
        string? background = cell.Background ?? component.Background;
        style.Background = string.IsNullOrWhiteSpace(background) || background.Equals("transparent", StringComparison.OrdinalIgnoreCase) ? "#FFFFFF" : background;
        // 覆盖底层文字的矩形不能用统一描边盖住不同四边；先无框正文快照，再按同一锚点画独立边。
        if (cell.BorderSides is not null) style.BorderLines = ReportBorderLines.None;
        buffer.AddDrawingShape(new(range.FirstRow, range.FirstColumn, placed.Bounds.Width, placed.Bounds.Height,
            ShapeKind.Rectangle, style.Background, style.BorderColor, style.BorderWidth, style, GetCellReference(range.FirstRow, range.FirstColumn)));
        if (cell.BorderSides is null) return;
        foreach (var edge in new[] { ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom })
        {
            var border = TableCellBorderResolver.Resolve(component, cell, edge); if (!border.Visible) continue;
            LayoutComponent outline = new() { BorderLines = edge, BorderColor = border.Color, BorderWidth = border.Width, Content = new TextLayoutContent { Text = string.Empty } };
            buffer.AddDrawingShape(new(range.FirstRow, range.FirstColumn, placed.Bounds.Width, placed.Bounds.Height, ShapeKind.Rectangle,
                null, border.Color, border.Width, outline));
        }
    }
}
