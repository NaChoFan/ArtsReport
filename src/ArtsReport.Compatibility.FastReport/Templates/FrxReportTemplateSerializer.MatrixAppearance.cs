using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>静态标题进入维度标题/总计标签；不把字段占位表达式或数字原型文字当作运行内容。</summary>
    private static void ApplyMatrixTemplateLabels(MatrixObject matrix, XElement element)
    {
        if (matrix.Appearance is not MatrixAppearanceTemplate appearance) return;
        for (int index = 0; index < matrix.RowDimensions.Count; index++)
        {
            if (!string.IsNullOrWhiteSpace(matrix.RowDimensions[index].Title) || (index == 0 && element.Attribute("CornerText") is not null)) continue;
            var label = appearance.Headers.Select(row => row.RowHeaders.ElementAtOrDefault(index)).FirstOrDefault(cell => cell is not null && cell.Expression is null && !string.IsNullOrWhiteSpace(cell.Text));
            if (label is not null) matrix.RowDimensions[index].Title = label.Text;
        }
        if (element.Attribute("TotalText") is null)
        {
            var label = appearance.Total?.RowHeaders.FirstOrDefault()
                ?? appearance.Headers.Select(row => row.Total).FirstOrDefault(cell => cell is not null && cell.Expression is null && !string.IsNullOrWhiteSpace(cell.Text));
            if (label is not null && label.Expression is null && !string.IsNullOrWhiteSpace(label.Text)) matrix.TotalText = label.Text;
        }
    }

    /// <summary>读取明确角色扩展或单指标原生行模板，未知行/列原型数量不推断。</summary>
    private static MatrixAppearanceTemplate? ReadMatrixAppearance(XElement element, XElement[] rows, XElement[] columns, bool restoreNativeCellPadding)
    {
        if (element.Element("ArtsReport.MatrixAppearance") is XElement saved)
            return new() { Headers = saved.Element("Headers")?.Elements("Row").Select(ReadAppearanceRow).ToList() ?? [],
                Detail = saved.Element("Detail") is XElement detail ? ReadAppearanceRow(detail) : new(),
                Subtotals = saved.Element("Subtotals")?.Elements("Row").Select(ReadAppearanceRow).ToList() ?? [],
                Total = saved.Element("Total") is XElement total ? ReadAppearanceRow(total) : null };
        XElement[] prototypes = element.Elements("TableRow").ToArray();
        if (rows.Length == 0 || columns.Length == 0 || rows[0].Name.LocalName != "Header" || columns[0].Name.LocalName != "Header"
            || rows.Concat(columns).Any(item => GetBool(item, "TotalsFirst", false))) return null;
        int cellCount = rows.Length + 1 + columns.Count(item => GetBool(item, "Totals", true));
        if (prototypes.Length != columns.Length + 1 + rows.Count(item => GetBool(item, "Totals", true))
            || prototypes.Any(item => item.Elements("TableCell").Count() != cellCount)) return null;
        MatrixRowAppearance ConvertRow(XElement row)
        {
            var cells = MapTableRow(row, restoreNativeCellPadding).Cells;
            MatrixRowAppearance result = new() { Height = row.Attribute("Height") is not null ? FromFastReportUnits(GetDouble(row, "Height", 0)) : 0,
                AutoSize = row.Attribute("AutoSize") is not null || GetBool(element, "AutoSize", true) ? GetBool(row, "AutoSize", false) : null,
                MinHeight = FromFastReportUnits(GetDouble(row, "MinHeight", 0)),
                MaxHeight = FromFastReportUnits(GetDouble(row, "MaxHeight", 1000)),
                RowHeaders = cells.Take(rows.Length).ToList(), Detail = cells[rows.Length],
                Subtotals = Enumerable.Range(0, columns.Length - 1).Select(_ => new TableCell()).ToList() };
            int position = rows.Length + 1;
            for (int level = columns.Length - 1; level > 0; level--)
                if (GetBool(columns[level], "Totals", true)) result.Subtotals[level - 1] = cells[position++];
            if (GetBool(columns[0], "Totals", true)) result.Total = cells[position];
            return result;
        }
        var appearance = new MatrixAppearanceTemplate { Headers = prototypes.Take(columns.Length).Select(ConvertRow).ToList(),
            Detail = ConvertRow(prototypes[columns.Length]), Subtotals = Enumerable.Range(0, rows.Length - 1).Select(_ => new MatrixRowAppearance()).ToList() };
        int rowIndex = columns.Length + 1;
        for (int level = rows.Length - 1; level > 0; level--)
            if (GetBool(rows[level], "Totals", true)) appearance.Subtotals[level - 1] = ConvertRow(prototypes[rowIndex++]);
        if (GetBool(rows[0], "Totals", true)) appearance.Total = ConvertRow(prototypes[rowIndex]);
        return appearance;
    }

    /// <summary>只在已覆盖静态手工行高及通用外观时撤除模板诊断，未覆盖的跨度、格式转换、子对象或脚本事件仍需显式披露。</summary>
    private static bool HasSupportedMatrixAppearance(XElement element, MatrixAppearanceTemplate? appearance)
    {
        if (appearance is null || HasUnverifiedNativeMatrixAutoSize(element)) return false;
        XElement[] prototypes = element.Elements("TableRow").ToArray();
        if (prototypes.Take(appearance.Headers.Count).SelectMany(row => row.Elements("TableCell")).Any(cell => cell.Element("Highlight") is not null)
            || prototypes.Skip(appearance.Headers.Count).Any(row => row.Elements("TableCell").Take(appearance.Detail.RowHeaders.Count).Any(cell => cell.Element("Highlight") is not null))) return false;
        HashSet<string> supported = new(StringComparer.Ordinal) { "Name", "Text", "AllowExpressions", "Font", "TextFill", "TextFill.Color", "Fill", "Fill.Color", "HorzAlign", "VertAlign", "Border.Lines", "Border.Color", "Border.Width", "Format.Format", "FormatString", "ColSpan", "RowSpan", "Format", "Format.UseLocale", "Format.DecimalDigits", "Format.DecimalSeparator", "Format.GroupSeparator", "Format.CurrencySymbol", "Format.PositivePattern", "Format.NegativePattern" };
        supported.Add("Format.PercentSymbol");
        supported.Add("Format.TrueText");
        supported.Add("Format.FalseText");
        supported.Add("ArtsReport.ExcelFormat");
        supported.Add("WordWrap");
        supported.Add("Padding");
        supported.Add("ArtsReport.LegacyPadding");
        HashSet<string> rowAttributes = new(StringComparer.Ordinal) { "Name", "Height", "AutoSize", "MinHeight", "MaxHeight" };
        return element.Elements("TableRow").All(row => !GetBool(row, "AutoSize", false) && row.Attribute("Height") is not null
            && row.Attributes().All(attribute => rowAttributes.Contains(attribute.Name.LocalName))
            && row.Elements().All(child => child.Name.LocalName == "TableCell")
            && row.Elements("TableCell").All(cell => cell.Elements().All(child => child.Name.LocalName is "Highlight" or "Formats") && HasSupportedHighlights(cell) && HasSupportedMatrixTemplateSpan(row, cell, prototypes, appearance)
                && HasSupportedNativeFormat(cell)
                && cell.Attributes().All(attribute => supported.Contains(attribute.Name.LocalName))));
    }

    /// <summary>原生行头跨度由运行树重算，二维角区正跨度在运行时截断；正文跨度和关闭原生模式的跨度仍诊断。</summary>
    private static bool HasSupportedMatrixTemplateSpan(XElement row, XElement cell, XElement[] prototypes, MatrixAppearanceTemplate appearance)
    {
        if (HasSupportedNativeColumnTemplateSpan(row, cell, appearance)) return true;
        if (row.Parent is XElement parent && GetBool(parent, "ArtsReport.NativeCorner", parent.Element("MatrixRows")?.Element("Header") is not null)
            && Array.IndexOf(prototypes, row) < appearance.Headers.Count
            && row.Elements("TableCell").TakeWhile(item => item != cell).Count() < appearance.Detail.RowHeaders.Count)
        {
            double cornerRows = GetDouble(cell, "RowSpan", 1), cornerColumns = GetDouble(cell, "ColSpan", 1);
            return cornerRows >= 1 && cornerRows == Math.Truncate(cornerRows) && cornerColumns >= 1 && cornerColumns == Math.Truncate(cornerColumns);
        }
        double rowSpan = GetDouble(cell, "RowSpan", 1);
        if (rowSpan != 1)
        {
            bool native = row.Parent is XElement matrix && GetBool(matrix, "ArtsReport.NativeRowHeaders", matrix.Element("MatrixRows")?.Element("Header") is not null);
            int rowIndex = Array.IndexOf(prototypes, row);
            int column = row.Elements("TableCell").TakeWhile(item => item != cell).Count();
            if (!native || rowIndex < appearance.Headers.Count || column >= appearance.Detail.RowHeaders.Count
                || rowSpan < 1 || rowSpan != Math.Truncate(rowSpan) || GetDouble(cell, "ColSpan", 1) != 1) return false;
        }
        double span = GetDouble(cell, "ColSpan", 1);
        if (span == 1) return true;
        if (appearance.Total is null || row != prototypes[^1] || cell != row.Elements("TableCell").FirstOrDefault()
            || span != Math.Truncate(span) || span < 2 || span > appearance.Detail.RowHeaders.Count) return false;
        var anchor = appearance.Total.RowHeaders.FirstOrDefault();
        if (anchor is null || string.IsNullOrWhiteSpace(anchor.Text) || !string.IsNullOrEmpty(anchor.Expression)) return false;
        return row.Elements("TableCell").Skip(1).Take((int)span - 1).All(item =>
            string.IsNullOrEmpty(GetString(item, "Text")) && GetDouble(item, "ColSpan", 1) == 1 && GetDouble(item, "RowSpan", 1) == 1);
    }

    /// <summary>列标题ColSpan由分组树重算；只有所属总计层的RowSpan也重算，角区、正文与其他层不放宽。</summary>
    private static bool HasSupportedNativeColumnTemplateSpan(XElement row, XElement cell, MatrixAppearanceTemplate appearance)
    {
        if (row.Parent is not XElement matrix || !GetBool(matrix, "ArtsReport.NativeColumnHeaders", matrix.Element("MatrixColumns")?.Element("Header") is not null)) return false;
        int layer = matrix.Elements("TableRow").TakeWhile(item => item != row).Count();
        int column = row.Elements("TableCell").TakeWhile(item => item != cell).Count();
        int headerColumns = appearance.Detail.RowHeaders.Count;
        if (layer >= appearance.Headers.Count || column < headerColumns) return false;
        double rowSpan = GetDouble(cell, "RowSpan", 1), columnSpan = GetDouble(cell, "ColSpan", 1);
        if (rowSpan < 1 || rowSpan != Math.Truncate(rowSpan) || columnSpan < 1 || columnSpan != Math.Truncate(columnSpan)) return false;
        if (rowSpan == 1) return true;
        if (column == headerColumns) return false;
        var levels = matrix.Element("MatrixColumns")?.Elements("Header").ToArray() ?? [];
        int position = headerColumns + 1;
        for (int level = levels.Length - 1; level >= 0; level--)
        {
            if (!GetBool(levels[level], "Totals", true)) continue;
            if (position++ == column) return layer == level;
        }
        return false;
    }

    /// <summary>产品扩展复用TableCell序列化的样式字段，毫米行高保持往返精度，不伪装原生完整表格模板。</summary>
    private static XElement CreateMatrixAppearanceElement(MatrixAppearanceTemplate appearance) => new("ArtsReport.MatrixAppearance",
        new XElement("Headers", appearance.Headers.Select(row => WriteAppearanceRow("Row", row))), WriteAppearanceRow("Detail", appearance.Detail),
        new XElement("Subtotals", appearance.Subtotals.Select(row => WriteAppearanceRow("Row", row))), appearance.Total is null ? null : WriteAppearanceRow("Total", appearance.Total));

    /// <summary>行角色与列角色分别保存，避免把动态合并跨度当成源模板坐标。</summary>
    private static XElement WriteAppearanceRow(string name, MatrixRowAppearance row) => new(name,
        row.AutoSize is bool autoSize ? new XAttribute("AutoSize", autoSize) : null,
        new XAttribute("MinHeight", row.MinHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XAttribute("MaxHeight", row.MaxHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XAttribute("Height", row.Height.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XElement("RowHeaders", row.RowHeaders.Select(cell => CreateTableCellElement(cell, null))),
        new XElement("Detail", CreateTableCellElement(row.Detail, null)),
        new XElement("Subtotals", row.Subtotals.Select(cell => CreateTableCellElement(cell, null))),
        row.Total is null ? null : new XElement("Total", CreateTableCellElement(row.Total, null)));

    /// <summary>只消费角色外观，单格读取委托现有通用表格映射，不复制字体/边框解析规则。</summary>
    private static MatrixRowAppearance ReadAppearanceRow(XElement row)
    {
        TableCell Cell(XElement item) => MapTableRow(new XElement("TableRow", new XElement(item))).Cells[0];
        return new() { Height = GetDouble(row, "Height", 0), MinHeight = GetDouble(row, "MinHeight", 0), MaxHeight = GetDouble(row, "MaxHeight", 0),
            AutoSize = row.Attribute("AutoSize") is not null ? GetBool(row, "AutoSize", false) : null,
            RowHeaders = row.Element("RowHeaders")?.Elements("TableCell").Select(Cell).ToList() ?? [],
            Detail = row.Element("Detail")?.Element("TableCell") is XElement detail ? Cell(detail) : new(),
            Subtotals = row.Element("Subtotals")?.Elements("TableCell").Select(Cell).ToList() ?? [],
            Total = row.Element("Total")?.Element("TableCell") is XElement total ? Cell(total) : null };
    }
}
