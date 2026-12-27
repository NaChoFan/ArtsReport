using System.Xml.Linq;
using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>原生FRX按每列保存格，即使被跨度覆盖；内部只让可见格参与布局，覆盖数据单独保留。</summary>
    private static void NormalizePhysicalTableRows(TableObject table, XElement source)
    {
        int columns = table.Columns.Count;
        // 历史产品样本允许紧凑行；只在明确完整物理网格时转换，不按空正文猜测覆盖格。
        if (columns == 0 || GetBool(source, "ArtsReport.CompactCells", false)
            || table.Rows.Any(row => row.Cells.Count != columns)) return;
        int[] occupiedUntil = new int[columns];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TableRow row = table.Rows[rowIndex]; List<TableCell> visible = [];
            for (int column = 0; column < columns; column++)
            {
                TableCell cell = row.Cells[column];
                if (occupiedUntil[column] > rowIndex)
                {
                    row.CoveredCells.Add(new() { Column = column, Cell = cell }); continue;
                }
                int span = Math.Max(1, cell.ColumnSpan), rowSpan = Math.Max(1, cell.RowSpan);
                if (span > columns - column || rowSpan > table.Rows.Count - rowIndex)
                    throw new ReportTemplateSerializationException($"表格“{table.Name}”的合并跨度超出物理网格范围。");
                for (int offset = 0; offset < span; offset++)
                {
                    if (occupiedUntil[column + offset] > rowIndex)
                        throw new ReportTemplateSerializationException($"表格“{table.Name}”存在相互重叠的合并区域。");
                    occupiedUntil[column + offset] = rowIndex + rowSpan;
                }
                visible.Add(cell);
            }
            row.Cells = visible;
        }
    }

    /// <summary>写为FastReport原生完整物理网格；覆盖格优先回写保存的数据，缺失位置才补空格。</summary>
    private static void WritePhysicalTableRows(XElement target, TableObject table, int columns, string? dataSource)
    {
        if (!TryBuildPhysicalTableGrid(table, columns, out var grid))
        {
            if (table.Rows.Any(row => row.CoveredCells.Count > 0))
                throw new ReportTemplateSerializationException($"表格“{table.Name}”的跨度与覆盖格不构成完整网格，不能回写物理结构。");
            // 历史模板及未完成的编辑可能有越界跨度；显式标记紧凑产品结构，保留原模型而不冒充原生网格。
            target.SetAttributeValue("ArtsReport.CompactCells", true);
            foreach (TableRow row in table.Rows)
            {
                XElement compact = CreatePhysicalTableRowElement(row);
                compact.Add(row.Cells.Select(cell => CreateTableCellElement(cell, dataSource, table))); target.Add(compact);
            }
            return;
        }
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TableRow row = table.Rows[rowIndex]; Dictionary<int, TableCell> cells = grid[rowIndex];
            XElement rowElement = CreatePhysicalTableRowElement(row);
            for (int index = 0; index < columns; index++)
                rowElement.Add(CreateTableCellElement(cells.GetValueOrDefault(index) ?? new TableCell(), dataSource, table));
            target.Add(rowElement);
        }
    }

    /// <summary>两种网格出口共用行尺寸写入；产品无限上限在原生端使用可表示的最大float，并保存产品意图。</summary>
    private static XElement CreatePhysicalTableRowElement(TableRow row)
    {
        XElement result = new("TableRow", new XAttribute("Height", FormatNumber(ToFastReportUnits(row.Height))),
            new XAttribute("AutoSize", row.AutoSize), new XAttribute("MinHeight", FormatNumber(ToFastReportUnits(row.MinHeight))),
            new XAttribute("MaxHeight", row.MaxHeight is { } maximum ? FormatNumber(ToFastReportUnits(maximum)) : float.MaxValue.ToString("R", CultureInfo.InvariantCulture)));
        if (row.MaxHeight is null) result.SetAttributeValue("ArtsReport.UnlimitedRowHeight", true);
        result.SetAttributeValue("PageBreak", row.PageBreak);
        result.SetAttributeValue("KeepRows", row.KeepRows);
        AddAttribute(result, "Name", row.Name);
        return result;
    }

    /// <summary>先判定紧凑模型能否无歧义展开；不能用补列/截短跨度改变历史模板的物理含义。</summary>
    private static bool TryBuildPhysicalTableGrid(TableObject table, int columns, out List<Dictionary<int, TableCell>> grid, bool requireComplete = false)
    {
        grid = [];
        int[] occupiedUntil = new int[columns];
        for (int row = 0; row < table.Rows.Count; row++)
        {
            int column = 0; Dictionary<int, TableCell> cells = [];
            foreach (TableCell cell in table.Rows[row].Cells)
            {
                while (column < columns && occupiedUntil[column] > row) column++;
                int span = Math.Max(1, cell.ColumnSpan), rows = Math.Max(1, cell.RowSpan);
                if (span > columns - column || rows > table.Rows.Count - row) return false;
                cells.Add(column, cell);
                for (int offset = 0; offset < span; offset++)
                {
                    if (occupiedUntil[column + offset] > row) return false;
                    occupiedUntil[column + offset] = row + rows;
                }
                column += span;
            }
            foreach (TableCoveredCell covered in table.Rows[row].CoveredCells)
            {
                if (covered.Column < 0 || covered.Column >= columns || occupiedUntil[covered.Column] <= row
                    || !cells.TryAdd(covered.Column, covered.Cell))
                    throw new ReportTemplateSerializationException($"表格“{table.Name}”的覆盖格位置无效或重复。");
            }
            // 准备结果必须是完整最终网格，不能像编辑中的模板那样以补空格猜测缺失内容。
            if (requireComplete && occupiedUntil.Any(until => until <= row)) return false;
            grid.Add(cells);
        }
        return true;
    }
}
