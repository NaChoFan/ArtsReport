using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>恢复单个动态行分组下并排的静态指标描述符，每个分组和总计必须具有相同的指标顺序、公式和数值格式。</summary>
    /// <param name="source">高级矩阵原始节点。</param>
    /// <param name="groups">动态行分组及可选的后置静态总计。</param>
    /// <param name="dataSource">当前矩阵的字段来源。</param>
    /// <param name="options">记录原始节点位置及严格拒绝策略。</param>
    /// <returns>带行指标的统一矩阵，不能保持聚合语义时跳过整个组件。</returns>
    /// <exception cref="ReportTemplateSerializationException">严格模式发现不支持的原型。</exception>
    private static MatrixObject? MapAdvancedRowMeasures(XElement source, XElement[] groups, string dataSource, ReportLoadOptions options)
    {
        string[] titles = groups[0].Elements().Select(item => GetString(item, "DisplayText") ?? "").ToArray();
        int count = titles.Length;
        var columns = source.Elements("TableColumn").ToArray();
        var rows = source.Elements("TableRow").ToArray();
        int headers = rows.Length - groups.Length * count;
        if (groups.Length > 2 || titles.Any(title => string.IsNullOrWhiteSpace(title) || title.Contains('[')) ||
            titles.Distinct(StringComparer.OrdinalIgnoreCase).Count() != count ||
            groups.Any(group => !group.Elements().Select(item => GetString(item, "DisplayText")).SequenceEqual(titles)) ||
            groups.SelectMany(group => group.Elements()).Any(item => item.Name != "Descriptor" || item.HasElements ||
                item.Attributes().Any(attribute => attribute.Name != "DisplayText")) ||
            headers < 1 || columns.Length < 3 || rows.Any(row => row.Elements("TableCell").Count() != columns.Length))
        {
            ReportUnsupported(source, options, "FRX_ADVMATRIX_METRIC_AXIS_UNSUPPORTED",
                "行指标需要一个动态行维度，分组与总计须含相同顺序的静态指标，且每个指标对应独立的完整原型行。已跳过该组件。");
            return null;
        }

        List<MatrixMeasureDefinition> measures = [];
        for (int index = 0; index < count; index++)
        {
            (MatrixAggregateKind Kind, string Field)? measure = null;
            XElement? format = null;
            foreach (var row in rows.Skip(headers + index).Where((_, position) => position % count == 0))
            foreach (var cell in row.Elements("TableCell").Skip(2))
            {
                var current = ReadAdvancedMeasure(GetString(cell, "Text"), dataSource);
                var currentFormat = new XElement("Format");
                if (HasSupportedNativeFormat(cell)) WriteNumberFormat(currentFormat, ReadNumberFormat(cell));
                if (current is null || measure is not null && current != measure || !HasSupportedNativeFormat(cell) ||
                    cell.Element("Formats") is not null || ReadValueFormat(cell) is not null ||
                    format is not null && !XNode.DeepEquals(format, currentFormat))
                {
                    ReportUnsupported(cell, options, "FRX_ADVMATRIX_MEASURE_UNSUPPORTED",
                        "同一行指标各明细格和合计格须使用相同的聚合、字段和数值格式，已跳过该组件。");
                    return null;
                }
                measure = current;
                format = currentFormat;
            }

            measures.Add(new MatrixMeasureDefinition
            {
                Title = titles[index], AggregateKind = measure!.Value.Kind,
                ValueExpression = NormalizeLocalExpression(source, measure.Value.Field), NumberFormat = ReadNumberFormat(format!),
            });
        }

        // 收拢重复原型后使用与单指标完全相同的行列语义和布局检查。每个指标的数字格式独立保存。
        var compact = new XElement(source);
        ResolveAdvancedRoleDefaults(compact);
        var headingSize = ReadMatrixSize(compact.Elements("TableColumn").ElementAt(1), true);
        bool perMeasure = ReadAdvancedMeasureStyles(compact, headers, measures, options.RestoreNativeCellPadding);
        foreach (var group in compact.Element("Rows")!.Elements()) group.RemoveNodes();
        compact.Elements("TableColumn").ElementAt(1).Remove();
        int position = 0;
        foreach (var row in compact.Elements("TableRow").ToArray())
        {
            int relative = position++ - headers;
            if (relative >= 0 && relative % count != 0) { row.Remove(); continue; }
            var cells = row.Elements("TableCell").ToArray();
            cells[1].Remove();
            cells[0].SetAttributeValue(relative < 0 ? "ColSpan" : "RowSpan", null);
            if (relative < 0) continue;
            foreach (var cell in cells.Skip(2))
                cell.Attributes().Where(a => a.Name == "Format" || a.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)).Remove();
        }

        if (!perMeasure && (columns[0].Attribute("Width")?.Value != columns[1].Attribute("Width")?.Value ||
            rows.Skip(headers).Select(row => GetString(row, "Height")).Distinct().Count() > 1 ||
            rows.Skip(headers).SelectMany(row => row.Elements("TableCell")).Any(cell => cell.HasElements ||
                cell.Attributes().Any(a => a.Name.LocalName is not ("Name" or "AllowExpressions" or "Text" or "RowSpan" or "Format") &&
                    !a.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)))))
            ReportUnsupported(source, options, "FRX_ADVMATRIX_METRIC_APPEARANCE",
                "指标行共用第一项的行高及通用样式，指标标题列沿用行标题宽度，各指标专属装饰和交互不能完整恢复。");

        var projected = new ReportLoadOptions { RestoreNativeCellPadding = options.RestoreNativeCellPadding };
        AttachMatrixProjectionContext(source, compact);
        var matrix = MapAdvancedMatrix(compact, projected);
        foreach (var issue in projected.Diagnostics) ReportUnsupported(source, options, issue.Code, issue.Message);
        if (matrix is not null)
        {
            matrix.RowMeasures = measures;
            if (perMeasure)
            {
                matrix.MeasureHeaderSize = headingSize;
                matrix.MeasureHeaderText = GetString(rows[0].Elements("TableCell").ElementAt(1), "Text") ?? "";
            }
        }
        return matrix;
    }

    /// <summary>保存高级矩阵已转换的指标清单。明确使用产品扩展名，避免误当普通矩阵的多个原生指标。</summary>
    /// <param name="measures">按行顺序排列的指标。</param>
    /// <returns>可由本产品重新读取的 FRX 节点。</returns>
    private static XElement WriteMatrixRowMeasures(IEnumerable<MatrixMeasureDefinition> measures)
    {
        var root = new XElement("ArtsReport.RowMeasures");
        foreach (var measure in measures)
        {
            var item = new XElement("Measure", new XAttribute("Title", measure.Title),
                new XAttribute("Function", measure.AggregateKind), OptionalAttribute("Expression", ToFrxExpression(measure.ValueExpression)));
            WriteNumberFormat(item, measure.NumberFormat);
            if (measure.DetailColumn is { } detail) item.Add(WriteMatrixSize("DetailColumn", detail));
            if (measure.TotalColumn is { } total) item.Add(WriteMatrixSize("TotalColumn", total));
            if (measure.Appearance is { } appearance) item.Add(CreateMatrixAppearanceElement(appearance));
            root.Add(item);
        }
        return root;
    }

    /// <summary>读取产品扩展指标清单，共用数值格式校验，不能将未知聚合默认为求和。</summary>
    /// <param name="root">已保存的指标配置。</param>
    /// <param name="options">接收不支持的配置诊断。</param>
    /// <returns>可重新计算的指标列表。</returns>
    /// <exception cref="ReportTemplateSerializationException">严格模式遇到无效指标。</exception>
    private static List<MatrixMeasureDefinition> ReadMatrixRowMeasures(XElement root, ReportLoadOptions options)
    {
        List<MatrixMeasureDefinition> measures = [];
        foreach (var item in root.Elements())
        {
            if (item.Name != "Measure" || !Enum.TryParse<MatrixAggregateKind>(GetString(item, "Function"), out var kind) ||
                !Enum.IsDefined(kind) || !HasSupportedNativeFormat(item))
            {
                ReportUnsupported(item, options, "FRX_ADVMATRIX_MEASURE_UNSUPPORTED", "行指标类型或格式无效，不能还原该指标。");
                continue;
            }
            measures.Add(new MatrixMeasureDefinition
            {
                Title = GetString(item, "Title") ?? "", AggregateKind = kind,
                Appearance = item.Element("ArtsReport.MatrixAppearance") is null ? null : ReadMatrixAppearance(item, [], [], false),
                DetailColumn = item.Element("DetailColumn") is { } detail ? ReadMatrixSize(detail, false) : null,
                TotalColumn = item.Element("TotalColumn") is { } total ? ReadMatrixSize(total, false) : null,
                ValueExpression = NormalizeLocalExpression(item, GetString(item, "Expression")), NumberFormat = ReadNumberFormat(item),
            });
        }
        return measures;
    }
}
