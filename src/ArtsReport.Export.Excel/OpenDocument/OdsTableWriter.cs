using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>把稀疏锚点和行区间写为原生ODF表格，重复空格与覆盖格不按矩形面积分配对象。</summary>
internal static class OdsTableWriter
{
    /// <summary>生成单个工作表，列宽/行高来自同一几何网格，按活动合并区间输出覆盖格。</summary>
    /// <param name="sheet">已验证且无重叠的原生单元格计划。</param>
    /// <param name="styles">当前工作簿唯一目录，允许物化时登记行列与字符样式。</param>
    /// <param name="number">输出序号，用于纸张主样式匹配。</param>
    /// <param name="token">行列物化合作取消。</param>
    /// <returns>可放入office:spreadsheet的原生table元素。</returns>
    internal static XElement Build(OdsWorksheet sheet, OdsStyleCatalog styles, int number, CancellationToken token)
    {
        int columns = Math.Max(1, Math.Max(sheet.Grid.Columns.Count - 1, sheet.Cells.Select(cell => cell.Range.LastColumn).DefaultIfEmpty(1).Max()));
        int rows = Math.Max(1, Math.Max(sheet.Grid.Rows.Count - 1, sheet.Cells.Select(cell => cell.Range.LastRow).DefaultIfEmpty(1).Max()));
        XElement table = new(Table + "table", new XAttribute(Table + "name", sheet.Name), new XAttribute(Table + "style-name", styles.Sheet(number)));
        if (sheet.Drawings.Count > 0) table.Add(OdsDrawingWriter.Build(sheet.Drawings, token));
        XElement? previousColumn = null;
        for (int column = 1; column <= columns; column++)
        {
            token.ThrowIfCancellationRequested(); string style = styles.Column(Interval(sheet.Grid.Columns, column));
            if (previousColumn?.Attribute(Table + "style-name")?.Value == style) IncrementRepeat(previousColumn, "number-columns-repeated");
            else { previousColumn = new(Table + "table-column", new XAttribute(Table + "style-name", style)); table.Add(previousColumn); }
        }
        XElement? header = sheet.HeaderRows > 0 ? new(Table + "table-header-rows") : null;
        if (header is not null) table.Add(header);
        var starts = sheet.Cells.GroupBy(cell => cell.Range.FirstRow).ToDictionary(group => group.Key, group => group.ToArray());
        var ends = sheet.Cells.GroupBy(cell => cell.Range.LastRow + 1).ToDictionary(group => group.Key, group => group.Select(cell => cell.Range.FirstColumn).ToArray());
        SortedDictionary<int, OdsCell> active = []; XElement? previousEmptyRow = null; bool previousWasHeader = false;
        for (int row = 1; row <= rows; row++)
        {
            token.ThrowIfCancellationRequested();
            if (ends.TryGetValue(row, out int[]? expired)) foreach (int column in expired) active.Remove(column);
            if (starts.TryGetValue(row, out OdsCell[]? starting)) foreach (OdsCell cell in starting) active.Add(cell.Range.FirstColumn, cell);
            string rowStyle = styles.Row(Interval(sheet.Grid.Rows, row)); bool inHeader = row <= sheet.HeaderRows;
            if (active.Count == 0 && previousEmptyRow?.Attribute(Table + "style-name")?.Value == rowStyle && previousWasHeader == inHeader)
            { IncrementRepeat(previousEmptyRow, "number-rows-repeated"); continue; }
            XElement output = new(Table + "table-row", new XAttribute(Table + "style-name", rowStyle)); int nextColumn = 1;
            foreach (OdsCell cell in active.Values)
            {
                if (cell.Range.FirstColumn > nextColumn) output.Add(Empty(cell.Range.FirstColumn - nextColumn));
                int span = cell.Range.LastColumn - cell.Range.FirstColumn + 1;
                if (cell.Range.FirstRow == row)
                {
                    output.Add(Cell(cell, styles));
                    if (span > 1) output.Add(Empty(span - 1, covered: true));
                }
                else output.Add(Empty(span, covered: true));
                nextColumn = cell.Range.LastColumn + 1;
            }
            if (nextColumn <= columns) output.Add(Empty(columns - nextColumn + 1));
            if (inHeader && header is not null) header.Add(output); else table.Add(output);
            previousEmptyRow = active.Count == 0 ? output : null; previousWasHeader = inHeader;
        }
        return table;
    }

    /// <summary>从已验证锚点写入一个原生类型值，显示文字与数据属性分离，永不生成公式属性。</summary>
    /// <param name="cell">锚点、合并范围和样式。</param>
    /// <param name="styles">字符样式目录。</param>
    /// <returns>ODF table-cell。</returns>
    private static XElement Cell(OdsCell cell, OdsStyleCatalog styles)
    {
        (OdsCellValue value, string styleName) = styles.ResolveValue(cell.Value, cell.StyleName);
        XElement output = new(Table + "table-cell", new XAttribute(Table + "style-name", styleName));
        int columns = cell.Range.LastColumn - cell.Range.FirstColumn + 1, rows = cell.Range.LastRow - cell.Range.FirstRow + 1;
        if (columns > 1) output.Add(new XAttribute(Table + "number-columns-spanned", columns));
        if (rows > 1) output.Add(new XAttribute(Table + "number-rows-spanned", rows));
        if (!value.PreserveText && value.NumericValue is double number && double.IsFinite(number))
            output.Add(new XAttribute(Office + "value-type", "float"), new XAttribute(Office + "value", number.ToString("R", CultureInfo.InvariantCulture)));
        else if (!value.PreserveText && value.DateTimeValue is DateTime date)
            output.Add(new XAttribute(Office + "value-type", "date"), new XAttribute(Office + "date-value",
                XmlConvert.ToString(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), XmlDateTimeSerializationMode.Unspecified)));
        else if (!value.PreserveText && value.TimeSpanValue is TimeSpan duration)
            output.Add(new XAttribute(Office + "value-type", "time"), new XAttribute(Office + "time-value", XmlConvert.ToString(duration)));
        else output.Add(new XAttribute(Office + "value-type", "string"));
        output.Add(OdsTextWriter.Paragraph(value, styles)); return output;
    }

    /// <summary>批量表示空白或被合并覆盖的原生格，不复制业务值。</summary>
    /// <param name="count">至少一个连续格。</param>
    /// <param name="covered">是否属于此前合并锚点。</param>
    /// <returns>可包含重复数的单个元素。</returns>
    private static XElement Empty(int count, bool covered = false) => count > 1
        ? new(Table + (covered ? "covered-table-cell" : "table-cell"), new XAttribute(Table + "number-columns-repeated", count))
        : new(Table + (covered ? "covered-table-cell" : "table-cell"));

    /// <summary>累加同样样式的连续空行或列，保持毫米几何且减少XML体积。</summary>
    /// <param name="element">前一个可重复元素。</param>
    /// <param name="attribute">行或列重复属性本地名。</param>
    private static void IncrementRepeat(XElement element, string attribute) =>
        element.SetAttributeValue(Table + attribute, (int?)element.Attribute(Table + attribute) is int count ? count + 1 : 2);

    /// <summary>取得一基网格段的毫米长度，空布局默认8mm。</summary>
    /// <param name="bounds">按几何排序的累计边界。</param>
    /// <param name="index">一基行或列序号。</param>
    /// <returns>对应段的正毫米尺寸。</returns>
    private static double Interval(IReadOnlyList<double> bounds, int index) => index < bounds.Count ? bounds[index] - bounds[index - 1] : 8;
}
