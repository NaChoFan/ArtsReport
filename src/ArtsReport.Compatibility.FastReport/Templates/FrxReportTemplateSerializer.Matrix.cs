using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>仅对全自动文字原型使用完整测量。混合角色、嵌套对象和动态样式仍保留原自动尺寸诊断。</summary>
    private static bool HasUnverifiedNativeMatrixAutoSize(XElement element) =>
        (element.Elements("TableColumn").Any() || element.Elements("TableRow").Any())
        && (GetBool(element, "AutoSize", true) || element.Elements("TableColumn").Any(column => GetBool(column, "AutoSize", false))
            || element.Elements("TableRow").Any(row => GetBool(row, "AutoSize", false)))
        && !HasMeasuredMatrixTextGrid(element);

    /// <summary>仅接受全行列显式自动、单指标、固定可见性的文字网格。尺寸及字号来自各角色，经过统一文字度量后按完整动态列分页。</summary>
    /// <param name="element">原生矩阵声明及其完整表格原型。</param>
    /// <returns>尺寸可按文字度量、限制、换行及跨格补差确定时返回真。各项格式和跨度还须通过对应的外观检查。</returns>
    private static bool HasMeasuredMatrixTextGrid(XElement element)
    {
        if (HasMeasuredAdvancedGrid(element)) return true;
        if (!GetBool(element, "AutoSize", true) || element.Attribute("Layout") is not null ||
            element.Element("MatrixCells")?.Elements("Cell").Any() != true ||
            element.Element("MatrixRows") is null || element.Element("MatrixColumns") is null ||
            element.Element("TableColumn") is null || element.Element("TableRow") is null) return false;
        foreach (var column in element.Elements("TableColumn"))
        {
            if (!GetBool(column, "AutoSize", false) || !IsMeasuredRole(column, "Width") ||
                column.Attributes().Any(a => a.Name.LocalName is not ("Name" or "Width" or "MinWidth" or "MaxWidth" or "AutoSize"))) return false;
        }
        foreach (var row in element.Elements("TableRow"))
        {
            if (!GetBool(row, "AutoSize", false) || !IsMeasuredRole(row, "Height") ||
                row.Elements("TableCell").Any(cell => cell.Elements().Any(item => item.Name != "Highlight") ||
                    !HasSupportedHighlights(cell) || string.IsNullOrWhiteSpace(GetString(cell, "Font")) ||
                    cell.Attributes().Any(a => a.Name.LocalName.EndsWith("Event", StringComparison.Ordinal)))) return false;
        }
        return true;
    }

    /// <summary>自动角色也必须有可恢复的设计基线和一致的尺寸约束，避免把未知宽高、负值或零上限转成默认值。</summary>
    /// <param name="role">行或列原型。</param>
    /// <param name="size">对应的 Width 或 Height 属性名。</param>
    /// <returns>设计尺寸为有限正数，且原生上下限合法时返回真。</returns>
    private static bool IsMeasuredRole(XElement role, string size)
    {
        double value = GetDouble(role, size, 0), min = GetDouble(role, "Min" + size, 0);
        double max = GetDouble(role, "Max" + size, size == "Width" ? 5000 : 1000);
        return double.IsFinite(value) && value > 0 && double.IsFinite(min) && min >= 0 &&
            double.IsFinite(max) && max >= Math.Max(.378, min);
    }

    /// <summary>原生显式零最大值表示零尺寸，产品零值表示不限；不可静默改变该边界语义。</summary>
    private static bool HasUnsupportedNativeMatrixZeroMaximum(XElement element) =>
        element.Elements("TableColumn").Any(column => column.Attribute("MaxWidth") is not null && GetDouble(column, "MaxWidth", 0) == 0)
        || element.Elements("TableRow").Any(row => row.Attribute("MaxHeight") is not null && GetDouble(row, "MaxHeight", 0) == 0);

    /// <summary>读取产品扩展或可识别单指标原生列角色；恢复自动策略不代表未覆盖的文本测量已严格兼容。</summary>
    private static MatrixColumnSizeTemplate? ReadMatrixColumnSizes(XElement element, XElement[] rows, XElement[] columns)
    {
        if (element.Element("ArtsReport.MatrixColumnSizes") is XElement saved)
            return new() { RowHeaders = saved.Element("RowHeaders")?.Elements("Column").Select(item => ReadMatrixSize(item, false)).ToList() ?? [],
                Detail = saved.Element("Detail") is XElement detail ? ReadMatrixSize(detail, false) : new(),
                Subtotals = saved.Element("Subtotals")?.Elements("Column").Select(item => ReadMatrixSize(item, false)).ToList() ?? [],
                Total = saved.Element("Total") is XElement total ? ReadMatrixSize(total, false) : null };
        XElement[] prototypes = element.Elements("TableColumn").ToArray();
        if (prototypes.Length == 0 || rows.Length == 0 || columns.Length == 0
            || prototypes.Any(item => item.Attribute("Width") is null)
            || columns.Any(item => GetBool(item, "TotalsFirst", false))
            || rows[0].Name.LocalName != "Header" || columns[0].Name.LocalName != "Header") return null;
        int totalCount = columns.Count(item => GetBool(item, "Totals", true));
        if (prototypes.Length != rows.Length + 1 + totalCount) return null;
        MatrixColumnSizeTemplate result = new() { RowHeaders = prototypes.Take(rows.Length).Select(item => ReadMatrixSize(item, true)).ToList(),
            Detail = ReadMatrixSize(prototypes[rows.Length], true), Subtotals = Enumerable.Range(0, columns.Length - 1).Select(_ => new MatrixColumnSize()).ToList() };
        int position = rows.Length + 1;
        // 原生模板从最内层的汇总列向外层总计排列；动态输出则按父组闭合点重复对应角色。
        for (int level = columns.Length - 1; level > 0; level--)
            if (GetBool(columns[level], "Totals", true)) result.Subtotals[level - 1] = ReadMatrixSize(prototypes[position++], true);
        if (GetBool(columns[0], "Totals", true)) result.Total = ReadMatrixSize(prototypes[position], true);
        return result;
    }

    /// <summary>原生列单位按既有FRX几何换算，产品扩展使用毫米且不二次转换。</summary>
    private static MatrixColumnSize ReadMatrixSize(XElement element, bool native)
    {
        double Unit(string name) { double value = GetDouble(element, name, 0); return native ? FromFastReportUnits(value) : value; }
        return new() { Width = Unit("Width"), MinWidth = Unit("MinWidth"),
            MaxWidth = native && element.Attribute("MaxWidth") is null ? FromFastReportUnits(5000) : Unit("MaxWidth"),
            // 原生全局关闭且角色省略时用继承false，保留用户后来开启全局的行为；全局开启但角色省略则保存模板实际默认false。
            AutoSize = element.Attribute("AutoSize") is not null || (native && GetBool(element.Parent!, "AutoSize", true)) ? GetBool(element, "AutoSize", false) : null };
    }

    /// <summary>角色定义保存为明确毫米产品扩展，不能宣称此节点是商业原生模板结构。</summary>
    private static XElement CreateMatrixColumnSizesElement(MatrixColumnSizeTemplate sizes) => new("ArtsReport.MatrixColumnSizes",
        new XElement("RowHeaders", sizes.RowHeaders.Select(size => WriteMatrixSize("Column", size))), WriteMatrixSize("Detail", sizes.Detail),
        new XElement("Subtotals", sizes.Subtotals.Select(size => WriteMatrixSize("Column", size))), sizes.Total is null ? null : WriteMatrixSize("Total", sizes.Total));

    /// <summary>写入完整上下限并用往返数值格式保存，避免重复保存积累尺寸量化误差。</summary>
    private static XElement WriteMatrixSize(string name, MatrixColumnSize size) => new(name,
        size.AutoSize is bool autoSize ? new XAttribute("AutoSize", autoSize) : null,
        new XAttribute("Width", size.Width.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XAttribute("MinWidth", size.MinWidth.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        new XAttribute("MaxWidth", size.MaxWidth.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>以显式历史节点为优先入口，否则读取原生描述符集合；不合并两套定义导致维度重复。</summary>
    private static XElement[] GetMatrixDescriptors(XElement element, string legacyName, string collectionName, string descriptorName)
    {
        XElement[] legacy = element.Elements(legacyName).ToArray();
        return legacy.Length > 0 ? legacy : element.Element(collectionName)?.Elements(descriptorName).ToArray() ?? [];
    }

    /// <summary>原生外层Totals对应总计，后续层对应父级小计；异构层级策略及前置总计尚不推断。</summary>
    private static void ApplyNativeMatrixTotals(MatrixObject matrix, XElement element, XElement[] rows, XElement[] columns, ReportLoadOptions options)
    {
        if (rows.FirstOrDefault()?.Name.LocalName == "Header")
        {
            matrix.ShowColumnTotals = GetBool(element, "ShowColumnTotal", GetBool(rows[0], "Totals", true));
            matrix.ShowSubtotals = GetBool(element, "ShowSubtotal", rows.Skip(1).Any(item => GetBool(item, "Totals", true)));
        }
        if (columns.FirstOrDefault()?.Name.LocalName == "Header")
        {
            matrix.ShowRowTotals = GetBool(element, "ShowRowTotal", GetBool(columns[0], "Totals", true));
            matrix.ShowColumnSubtotals = GetBool(element, "ShowColumnSubtotal", columns.Skip(1).Any(item => GetBool(item, "Totals", true)));
        }
        foreach (XElement[] axis in new[] { rows, columns })
        {
            if (axis.FirstOrDefault()?.Name.LocalName != "Header") continue;
            if (axis.Skip(1).Select(item => GetBool(item, "Totals", true)).Distinct().Count() > 1)
                ReportUnsupported(axis[1], options, "FRX_MATRIX_LEVEL_TOTALS_UNSUPPORTED", "不同内层维度的Totals策略尚不能分别恢复，当前统一显示父级小计。");
            foreach (XElement header in axis)
                if (GetBool(header, "TotalsFirst", false) || GetBool(header, "SuppressTotals", false) || GetBool(header, "PageBreak", false))
                    ReportUnsupported(header, options, "FRX_MATRIX_HEADER_BEHAVIOR_UNSUPPORTED", "原生维度的前置总计、单值抑制或组分页行为尚未实现，请保留原模板。");
        }
    }

    /// <summary>显式百分比和自定义聚合不能被默认为普通求和；未实现语义统一走有损导入诊断。</summary>
    private static void DiagnoseNativeMatrixValues(XElement element, XElement[] cells, ReportLoadOptions options)
    {
        foreach (XElement cell in cells)
        {
            string? percent = GetString(cell, "Percent");
            if (!string.IsNullOrWhiteSpace(percent) && !string.Equals(percent, "None", StringComparison.OrdinalIgnoreCase))
                ReportUnsupported(cell, options, "FRX_MATRIX_PERCENT_UNSUPPORTED", "Matrix指标百分比计算尚未实现，当前只读取普通聚合表达式。");
            string? function = GetString(cell, "Function") ?? GetString(cell, "AggregateFunction");
            if (function is not null && function.ToLowerInvariant() is not ("sum" or "count" or "avg" or "average" or "min" or "minimum" or "max" or "maximum"))
                ReportUnsupported(cell, options, "FRX_MATRIX_AGGREGATE_UNSUPPORTED", "未支持该Matrix指标聚合方式，不能保证当前求和结果等价。");
        }
    }
}
