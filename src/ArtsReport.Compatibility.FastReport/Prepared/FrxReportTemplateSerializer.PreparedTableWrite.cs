using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>把最终紧凑布局还原为有界完整物理网格；逐格计预算，不使用模板的缺格补猜兼容分支。</summary>
    private static XElement CreatePreparedTableElement(LayoutComponent component, LayoutRectangle band, FpxReadBudget budget)
    {
        if (component.Content is not TableLayoutContent table) throw new InvalidDataException("准备表格缺少最终布局内容。");
        ValidatePreparedGridSize(table.ColumnWidths.Count, table.Rows.Count);
        int columns = table.ColumnWidths.Count; long cellsCount = 0;
        foreach (var row in table.Rows)
        {
            budget.CancellationToken.ThrowIfCancellationRequested();
            cellsCount += row.Cells.Count;
            if (row.Cells.Count > 10_000 || cellsCount > 100_000) throw new InvalidDataException("准备表格单元格数量超过限额。");
            long count = row.Cells.Sum(cell => (long)Math.Max(1, cell.ColumnSpan));
            if (count > 10_000) throw new InvalidDataException("准备表格逻辑列数超过限额。");
            columns = Math.Max(columns, (int)count);
        }
        ValidatePreparedGridSize(columns, table.Rows.Count);
        TableObject core = new(); Dictionary<TableCell, TableLayoutCell> values = [];
        foreach (var row in table.Rows)
        {
            budget.CancellationToken.ThrowIfCancellationRequested();
            TableRow target = new();
            foreach (var cell in row.Cells)
            {
                budget.CancellationToken.ThrowIfCancellationRequested();
                if (cell.ColumnSpan < 1 || cell.ColumnSpan > columns || cell.RowSpan < 1 || cell.RowSpan > table.Rows.Count) throw new InvalidDataException("准备表格合并跨度无效或超过网格。");
                TableCell identity = new() { ColumnSpan = cell.ColumnSpan, RowSpan = cell.RowSpan }; target.Cells.Add(identity); values.Add(identity, cell);
            }
            core.Rows.Add(target);
        }
        if (!TryBuildPhysicalTableGrid(core, columns, out var grid, true)) throw new InvalidDataException("准备表格合并不构成完整物理网格。");
        var widths = table.ResolveColumnWidths(component.Bounds.Width);
        if (widths.Count != columns) throw new InvalidDataException("准备表格列宽数量与物理网格不一致。");
        XElement result = new("TableResult", new XAttribute("FixedRows", Math.Min(table.HeaderRowCount, Math.Max(0, table.Rows.Count - 1))), new XAttribute("FixedColumns", Math.Min(table.HeaderColumnCount, Math.Max(0, columns - 1))),
            new XAttribute("RepeatHeaders", table.RepeatHeader), new XAttribute("ArtsReport.HeaderRowCount", table.HeaderRowCount), new XAttribute("ArtsReport.HeaderColumnCount", table.HeaderColumnCount),
            new XAttribute("ArtsReport.HorizontalPagination", table.HorizontalPagination), new XAttribute("ArtsReport.VerticalPagination", table.VerticalPagination), new XAttribute("ArtsReport.SplitRowSpans", table.SplitRowSpans),
            new XAttribute("ArtsReport.TableKind", component.ComponentKind), new XAttribute("Layout", table.HorizontalPageOrder), new XAttribute("Fill", component.Background ?? "Transparent"),
            new XAttribute("Border.Color", component.BorderColor), FpxPreparedLayoutWriter.A("Border.Width", component.BorderWidth));
        for (int column = 0; column < columns; column++)
        {
            XElement axis = new("TableColumn", FpxPreparedLayoutWriter.A("Width", widths[column] * 3.78));
            if (table.ColumnPagination.Count != 0)
            {
                if (table.ColumnPagination.Count != columns) throw new InvalidDataException("准备表格分页列声明数量无效。");
                axis.SetAttributeValue("ArtsReport.AxisPagination", true); axis.SetAttributeValue("PageBreak", table.ColumnPagination[column].PageBreak); axis.SetAttributeValue("KeepColumns", table.ColumnPagination[column].KeepColumns);
            }
            FpxPreparedLayoutWriter.Count(axis, 6, budget); result.Add(axis);
        }
        for (int row = 0; row < table.Rows.Count; row++)
        {
            XElement target = new("TableRow", FpxPreparedLayoutWriter.A("Height", table.Rows[row].Height * 3.78), new XAttribute("PageBreak", table.Rows[row].PageBreak), new XAttribute("KeepRows", table.Rows[row].KeepRows));
            FpxPreparedLayoutWriter.Count(target, 6, budget);
            for (int column = 0; column < columns; column++)
            {
                XElement cell = grid[row].TryGetValue(column, out TableCell? identity) ? CreatePreparedTableCell(values[identity], component) : new("TableCell");
                FpxPreparedLayoutWriter.Count(cell, 7, budget); target.Add(cell);
            }
            result.Add(target);
        }
        WritePreparedFrame(result, component, band); FpxSnapshotMetadata.WriteComponent(result, component); return result;
    }
}
