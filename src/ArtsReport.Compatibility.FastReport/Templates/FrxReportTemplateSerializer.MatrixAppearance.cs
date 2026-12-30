using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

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
            return new() { Title = saved.Element("Title") is XElement title ? ReadAppearanceRow(title) : null,
                Headers = saved.Element("Headers")?.Elements("Row").Select(ReadAppearanceRow).ToList() ?? [],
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
            foreach (var (cell, source) in cells.Zip(row.Elements("TableCell")))
                if (ReadMatrixGlassFill(source) is { } fill) cell.Background = fill;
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
        if (rows.Length == 1 && columns.Length == 1)
        {
            ReadHeaderPictures(prototypes[0].Elements("TableCell").ElementAt(1), appearance.Headers[0].Detail);
            ReadHeaderPictures(prototypes[1].Elements("TableCell").First(), appearance.Detail.RowHeaders[0]);
        }
        return appearance;
    }

    /// <summary>只在已覆盖静态手工行高及通用外观时撤除模板诊断，未覆盖的跨度、格式转换、子对象或脚本事件仍需显式披露。</summary>
    private static bool HasSupportedMatrixAppearance(XElement element, MatrixAppearanceTemplate? appearance)
    {
        if (appearance is null || HasUnverifiedNativeMatrixAutoSize(element)) return false;
        if (element.Elements("TableColumn").Select((column, i) => (column, i)).Any(entry =>
            !GetBool(entry.column, "Visible", true) && (entry.i != 0 || appearance.Detail.RowHeaders.Count != 1))) return false;
        XElement[] prototypes = element.Elements("TableRow").ToArray();
        if (prototypes.Take(appearance.Headers.Count).SelectMany(row => row.Elements("TableCell")).Any(cell => cell.Element("Highlight") is not null)
            || prototypes.Skip(appearance.Headers.Count).Any(row => row.Elements("TableCell").Take(appearance.Detail.RowHeaders.Count).Any(cell => cell.Element("Highlight") is not null))) return false;
        HashSet<string> supported = MatrixStyleAttributes();
        HashSet<string> rowAttributes = new(StringComparer.Ordinal) { "Name", "Height", "AutoSize", "MinHeight", "MaxHeight" };
        // 上方已判定所有自动角色能否由全自动文字网格测量，仍逐格核实跨度、格式与样式。
        return element.Elements("TableRow").All(row => row.Attribute("Height") is not null
            && row.Attributes().All(attribute => rowAttributes.Contains(attribute.Name.LocalName))
            && row.Elements().All(child => child.Name.LocalName == "TableCell")
            && row.Elements("TableCell").All(cell => cell.Elements().All(child => child.Name.LocalName is "Highlight" or "Formats"
                || IsSupportedMatrixPicture(child, prototypes, appearance)) && HasSupportedHighlights(cell) && HasSupportedMatrixTemplateSpan(row, cell, prototypes, appearance)
                && HasSupportedNativeFormat(cell)
                && HasSupportedMatrixFill(cell, supported)));
    }

    /// <summary>普通单指标与多指标原型共用的静态外观白名单。动态内容、事件和跨度另行验证。</summary>
    private static HashSet<string> MatrixStyleAttributes() => new(StringComparer.Ordinal)
    {
        "Name", "Text", "AllowExpressions", "Font", "TextFill", "TextFill.Color", "Fill", "Fill.Color", "HorzAlign", "VertAlign",
        "Border.Lines", "Border.Color", "Border.Width", "Format.Format", "FormatString", "ColSpan", "RowSpan", "Format", "Format.UseLocale",
        "Format.DecimalDigits", "Format.DecimalSeparator", "Format.GroupSeparator", "Format.CurrencySymbol", "Format.PositivePattern",
        "Format.NegativePattern", "Format.PercentSymbol", "Format.TrueText", "Format.FalseText", "ArtsReport.ExcelFormat", "WordWrap",
        "Padding", "ArtsReport.LegacyPadding",
    };

    /// <summary>固定白字表头的透明高光不会改变文字颜色。其他文字、斜纹、子对象和特殊混合模式仍不能作为保真导入。</summary>
    /// <param name="cell">原生矩阵角色单元格。</param>
    /// <param name="supported">普通单元格已经支持的属性。</param>
    /// <returns>属性均受支持且高光可按原始白色比例绘制时返回真。</returns>
    private static bool HasSupportedMatrixFill(XElement cell, HashSet<string> supported)
    {
        if (GetString(cell, "Fill") != "Glass") return cell.Attributes().All(a => supported.Contains(a.Name.LocalName));
        var column = cell.Parent?.Parent?.Elements("TableColumn").ElementAtOrDefault(cell.ElementsBeforeSelf("TableCell").Count());
        bool hidden = column is not null && !GetBool(column, "Visible", true);
        return ReadMatrixGlassFill(cell) is not null && !cell.HasElements &&
            (hidden || !GetBool(cell, "Fill.Hatch", true) && NormalizeColor(GetString(cell, "TextFill") ?? GetString(cell, "TextFill.Color"), null)?.Equals("#ffffff", StringComparison.OrdinalIgnoreCase) == true) &&
            cell.Attributes().All(a => supported.Contains(a.Name.LocalName) || a.Name.LocalName is "Fill.Blend" or "Fill.Hatch");
    }

    /// <summary>无斜纹玻璃填充只接受显式混合比例及实心底色。缺失、越界和动态形式继续报告无法恢复。</summary>
    /// <param name="cell">原生或本产品导出的矩阵角色格。</param>
    /// <returns>可供统一矩阵布局读取的背景，无效时为空。</returns>
    private static string? ReadMatrixGlassFill(XElement cell)
    {
        if (GetString(cell, "Fill") != "Glass" || !bool.TryParse(GetString(cell, "Fill.Hatch"), out var hatch) ||
            NormalizeColor(GetString(cell, "Fill.Color"), null) is not { Length: 7 } color || !color.Skip(1).All(Uri.IsHexDigit)) return null;
        double blend = GetDouble(cell, "Fill.Blend", double.NaN);
        if (!double.IsFinite(blend) || blend is < 0 or > 1) return null;
        return hatch ? MatrixGlassFill.CreateHatched(color, blend) : MatrixGlassFill.Create(color, blend);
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
        appearance.Title is null ? null : WriteAppearanceRow("Title", appearance.Title),
        new XElement("Headers", appearance.Headers.Select(row => WriteAppearanceRow("Row", row, appearance.Headers.Count == 1 && row.RowHeaders.Count == 1))),
        WriteAppearanceRow("Detail", appearance.Detail, appearance.Headers.Count == 1 && appearance.Detail.RowHeaders.Count == 1),
        new XElement("Subtotals", appearance.Subtotals.Select(row => WriteAppearanceRow("Row", row))), appearance.Total is null ? null : WriteAppearanceRow("Total", appearance.Total));

    /// <summary>行角色与列角色分别保存，避免把动态合并跨度当成源模板坐标。</summary>
    private static XElement WriteAppearanceRow(string name, MatrixRowAppearance row, bool headerPictures = false) => new(name,
        row.AutoSize is bool autoSize ? new XAttribute("AutoSize", autoSize) : null,
        new XAttribute("MinHeight", row.MinHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XAttribute("MaxHeight", row.MaxHeight.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XAttribute("Height", row.Height.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XElement("RowHeaders", row.RowHeaders.Select(cell => WriteMatrixAppearanceCell(cell, headerPictures && name == "Detail"))),
        new XElement("Detail", WriteMatrixAppearanceCell(row.Detail, headerPictures && name == "Row")),
        new XElement("Subtotals", row.Subtotals.Select(cell => WriteMatrixAppearanceCell(cell))),
        row.Total is null ? null : new XElement("Total", WriteMatrixAppearanceCell(row.Total)));

    /// <summary>矩阵角色按原生玻璃属性写回，避免普通实色写入路径截断底色和混合比例。</summary>
    /// <param name="cell">当前外观模板。</param>
    /// <param name="headerPictures">是否支持来自分组首条记录的字段图片。</param>
    /// <returns>保留外观和其他单元格属性的节点。</returns>
    private static XElement WriteMatrixAppearanceCell(TableCell cell, bool headerPictures = false)
    {
        var element = CreateTableCellElement(cell, null, matrixHeader: headerPictures);
        if (!MatrixGlassFill.TryRead(cell.Background, out string color, out double blend)) return element;
        element.SetAttributeValue("Fill", "Glass");
        element.SetAttributeValue("Fill.Color", color);
        element.SetAttributeValue("Fill.Blend", blend);
        element.SetAttributeValue("Fill.Hatch", MatrixGlassFill.HasHatch(cell.Background));
        return element;
    }

    /// <summary>只消费角色外观，单格读取委托现有通用表格映射，不复制字体/边框解析规则。</summary>
    private static MatrixRowAppearance ReadAppearanceRow(XElement row)
    {
        // 产品角色扩展只恢复显式数据字段图片。其他子对象由原生导入能力检查负责诊断。
        TableCell Cell(XElement item)
        {
            var cell = MapTableRow(new XElement("TableRow", new XElement(item))).Cells[0];
            if (ReadMatrixGlassFill(item) is { } fill) cell.Background = fill;
            ReadHeaderPictures(item, cell);
            return cell;
        }
        return new() { Height = GetDouble(row, "Height", 0), MinHeight = GetDouble(row, "MinHeight", 0), MaxHeight = GetDouble(row, "MaxHeight", 0),
            AutoSize = row.Attribute("AutoSize") is not null ? GetBool(row, "AutoSize", false) : null,
            RowHeaders = row.Element("RowHeaders")?.Elements("TableCell").Select(Cell).ToList() ?? [],
            Detail = row.Element("Detail")?.Element("TableCell") is XElement detail ? Cell(detail) : new(),
            Subtotals = row.Element("Subtotals")?.Elements("TableCell").Select(Cell).ToList() ?? [],
            Total = row.Element("Total")?.Element("TableCell") is XElement total ? Cell(total) : null };
    }
}
