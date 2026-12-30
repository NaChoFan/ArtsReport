using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>固定网格中省略的原型行高沿用表格默认值。只有与矩阵设计总高相符才恢复，隐藏行、自动尺寸和不完整几何沿用原诊断。</summary>
    /// <param name="source">包含原始行高及设计高度的节点。</param>
    /// <returns>补全缺省高度的独立副本，或无需转换的原节点。</returns>
    private static XElement ResolveNativeMatrixDefaultHeights(XElement source)
    {
        if (source.Element("MatrixCells") is null || source.Attribute("Height") is null ||
            HasUnverifiedNativeMatrixAutoSize(source)) return source;
        var rows = source.Elements("TableRow").ToArray();
        if (rows.All(row => row.Attribute("Height") is not null) || rows.Any(row => !GetBool(row, "Visible", true))) return source;
        double height = rows.Sum(row => GetDouble(row, "Height", 18.9));
        if (!double.IsFinite(height) || Math.Abs(GetDouble(source, "Height", 0) - height) > .01) return source;
        var grid = new XElement(source);
        AttachMatrixProjectionContext(source, grid);
        foreach (var row in grid.Elements("TableRow").Where(row => row.Attribute("Height") is null))
            row.SetAttributeValue("Height", 18.9);
        return grid;
    }

    /// <summary>原生单轴矩阵在空轴上只有一个固定分组。补入可编辑的常量表达式，不多生成重复合计。</summary>
    /// <param name="source">保留原始模板的空集合，区分单轴和缺失的旧版维度。</param>
    /// <param name="rows">输入原始行描述符。只有显式空行轴和有效列轴并存时才追加常量。</param>
    /// <param name="columns">输入原始列描述符。仅当行轴有效且显式空列轴时补入标题。</param>
    private static void ResolveNativeSingleAxis(XElement source, ref XElement[] rows, ref XElement[] columns)
    {
        if (source.Element("MatrixCells") is null || source.Attribute("RowExpression") is not null ||
            source.Attribute("ColumnExpression") is not null || rows.Length == 0 && columns.Length == 0) return;

        var group = new XElement("Header", new XAttribute("Expression", "\" \""), new XAttribute("Totals", false));
        if (rows.Length == 0 && source.Element("MatrixRows") is { HasElements: false }) rows = [group];
        if (columns.Length != 0 || source.Element("MatrixColumns") is not { HasElements: false }) return;

        // 单列原型的第二行仅用于编辑器拖放。标题行作为该列唯一的显示名称，不执行任意标题代码。
        if (GetBool(source, "ShowTitle", false) &&
            source.Elements("TableRow").ElementAtOrDefault(1) is { } placeholder && !GetBool(placeholder, "Visible", true))
        {
            var label = (string?)source.Element("TableRow")?.Elements("TableCell").ElementAtOrDefault(rows.Length)?.Attribute("Text");
            if (!string.IsNullOrWhiteSpace(label) && label.IndexOfAny(['[', ']', '"', '\\', '\r', '\n']) < 0)
                group.SetAttributeValue("Expression", $"\"{label}\"");
        }
        columns = [group];
    }

    /// <summary>把标题行和重复指标从物理网格分离，交由原有的单指标尺寸和样式映射复用。仅复制需要变换的原型。</summary>
    /// <param name="source">原生矩阵节点，同时保留它用于路径及行号诊断。</param>
    /// <param name="matrix">接收静态标题和独立指标的通用模型。</param>
    /// <param name="cells">按原始次序排列的指标描述符。</param>
    /// <param name="options">控制有损格式的诊断策略。</param>
    /// <returns>用于读取通用角色的投影。结构不明时保留原网格，触发原有严格检查。</returns>
    private static XElement ProjectNativeMatrixGrid(XElement source, MatrixObject matrix, XElement[] cells, ReportLoadOptions options)
    {
        if (source.Element("MatrixCells") is null || source.Element("TableRow") is null) return source;
        if (cells.Length > 1) return ProjectMultipleMeasures(source, matrix, cells, options);
        if (!GetBool(source, "ShowTitle", false)) return source;
        var rows = source.Elements("TableRow").ToArray();
        int left = matrix.RowDimensions.Count;
        var titleCell = rows[0].Elements("TableCell").ElementAtOrDefault(left);
        if (left == 0 || titleCell is null || rows.Length < 2 || GetString(titleCell, "Text") is not { Length: > 0 } title ||
            title.IndexOfAny(['[', ']', '"', '\\', '\r', '\n']) >= 0) return source;
        var grid = new XElement(source);
        if (source.Element("MatrixColumns") is { HasElements: false } && !GetBool(rows[1], "Visible", true))
        {
            grid.Elements("TableRow").ElementAt(1).Remove();
        }
        else
        {
            grid.Element("TableRow")!.Remove();
            matrix.Title = title;
        }
        if (rows[0].Descendants("TableCell").Any(cell => cell.HasElements ||
            cell.Attributes().Any(attribute => attribute.Name.LocalName.EndsWith("Event", StringComparison.Ordinal))))
            ReportUnsupported(source, options, "FRX_MATRIX_TEMPLATE_UNSUPPORTED", "矩阵标题行中的子对象和交互事件暂不能恢复。");
        return grid;
    }

    /// <summary>保存额外标题行的行高和标题两侧的独立外观，重用表格对字体、边框和内边距的读取。</summary>
    /// <param name="source">已通过静态标题检查的矩阵。</param>
    /// <param name="options">原生内边距开关。</param>
    /// <returns>仅用于绘制标题的角色样式，不保存设计期占位格。</returns>
    private static MatrixRowAppearance ReadMatrixTitleAppearance(XElement source, ReportLoadOptions options)
    {
        var row = MapTableRow(ResolveNativeMatrixDefaultHeights(source).Element("TableRow")!, options.RestoreNativeCellPadding);
        int left = Math.Clamp(source.Element("MatrixRows")?.Elements("Header").Count() ?? 0, 1, row.Cells.Count - 1);
        return new()
        {
            Height = row.Height, AutoSize = row.AutoSize, MinHeight = row.MinHeight, MaxHeight = row.MaxHeight ?? 0,
            RowHeaders = row.Cells.Take(left).ToList(), Detail = row.Cells[left],
        };
    }

    /// <summary>展开单层行列维度下的纵排或横排指标。每项的聚合、数字格式和标题相互独立。</summary>
    /// <param name="source">原生矩阵及原型格。</param>
    /// <param name="matrix">仅在网格和标题检查全部成功后接收指标。</param>
    /// <param name="cells">原生指标表达式、聚合声明。</param>
    /// <param name="options">未能复用的独立装饰通过原节点报告。</param>
    /// <returns>收拢为首个指标的样式网格，未能可靠投影时返回原节点。</returns>
    private static XElement ProjectMultipleMeasures(XElement source, MatrixObject matrix, XElement[] cells, ReportLoadOptions options)
    {
        if (matrix.RowDimensions.Count != 1 || matrix.ColumnDimensions.Count != 1 ||
            GetBool(source, "ShowTitle", false) || matrix.RowMeasures.Count != 0 ||
            cells.Any(cell => cell.Name != "Cell" || GetString(cell, "Percent") is not (null or "None"))) return source;

        bool across = matrix.MeasuresSideBySide;
        int count = cells.Length;
        var rows = source.Elements("TableRow").Select(row => row.Elements("TableCell").ToArray()).ToArray();
        var columns = source.Elements("TableColumn").ToArray();
        int width = across ? 1 + count * (matrix.ShowRowTotals ? 2 : 1) : matrix.ShowRowTotals ? 4 : 3;
        int height = across ? matrix.ShowColumnTotals ? 4 : 3 : 1 + count * (matrix.ShowColumnTotals ? 2 : 1);
        if (rows.Length != height || columns.Length != width || rows.Any(row => row.Length != width)) return source;

        List<MatrixMeasureDefinition> measures = [];
        HashSet<string> titles = new(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < count; index++)
        {
            var heading = across ? rows[1][1 + index] : rows[1 + index][1];
            var detail = across ? rows[2][1 + index] : rows[1 + index][2];
            var title = GetString(heading, "Text");
            var expression = NormalizeLocalExpression(cells[index], GetString(cells[index], "Expression"));
            var kind = MapAggregateKind(GetString(cells[index], "Function") ?? GetString(cells[index], "AggregateFunction"));
            if (string.IsNullOrWhiteSpace(title) || title.Contains('[') || !titles.Add(title) ||
                kind != MatrixAggregateKind.Count && string.IsNullOrWhiteSpace(expression) ||
                !HasSupportedNativeFormat(detail) || ReadValueFormat(detail) is not null) return source;
            measures.Add(new()
            {
                Title = title, ValueExpression = expression, AggregateKind = kind,
                NumberFormat = ReadNumberFormat(detail),
                DetailColumn = across ? ReadMatrixSize(columns[index + 1], true) : null,
                TotalColumn = across && matrix.ShowRowTotals ? ReadMatrixSize(columns[index + count + 1], true) : null,
            });
        }

        // 先检查所有实际角色，折叠物理网格时不允许丢失被移除位置的事件、格式或独立样式。
        matrix.RowMeasures = measures;
        if (!across)
        {
            matrix.MeasureHeaderText = GetString(rows[0][1], "Text") ?? string.Empty;
            matrix.MeasureHeaderSize = ReadMatrixSize(columns[1], true);
        }
        if (!ReadMetricAppearances(source, matrix, rows, options))
            ReportUnsupported(source, options, "FRX_MATRIX_METRIC_APPEARANCE",
                "多指标原型含未支持的跨度、事件、对象或格式，已保留可识别的聚合和布局。");
        var grid = new XElement(source);
        var gridRows = grid.Elements("TableRow").ToArray();
        gridRows.Where((_, i) => across ? i == 1 : i > 0 && (i - 1) % count != 0).Remove();
        grid.Elements("TableColumn").Where((_, i) => across ? i > 0 && (i - 1) % count != 0 : i == 1).Remove();
        foreach (var row in grid.Elements("TableRow"))
        {
            var items = row.Elements("TableCell").ToArray();
            items.Where((_, i) => across ? i > 0 && (i - 1) % count != 0 : i == 1).Remove();
            items[0].SetAttributeValue("RowSpan", null);
            foreach (var item in row.Elements("TableCell").Skip(1))
            {
                item.SetAttributeValue("ColSpan", null);
                // 首个指标的货币格式不能泄漏给无格式的其他指标。
                item.Attributes().Where(a => a.Name == "Format" || a.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)).Remove();
            }
        }
        return grid;
    }
}
