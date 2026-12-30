using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>把单路径双轴、各层后置汇总的高级矩阵转换为现有矩阵布局角色，保留原型尺寸、外观和数据绑定。</summary>
    /// <param name="source">带原始位置的 AdvMatrixObject 节点。</param>
    /// <param name="options">导入策略和保留源位置的诊断集合。</param>
    /// <returns>可编辑的统一矩阵。不能可靠映射数据语义时，宽松模式给出诊断并跳过整个组件。</returns>
    /// <exception cref="ReportTemplateSerializationException">严格模式发现不能保留的结构或行为。</exception>
    private static MatrixObject? MapAdvancedMatrix(XElement source, ReportLoadOptions options)
    {
        if (source.Element("Rows") is null || source.Element("Columns") is null)
            return MapAdvancedMatrixCore(source, options);
        if (TryProjectAdvancedBranches(source, options) is { } advanced) return advanced;
        if (TryProjectAdvancedControls(source, options) is { } interactive) return interactive;
        return MapAdvancedMatrixCore(source, options);
    }

    /// <summary>处理已经确认只含单路径轴、标准明细与后置汇总的矩阵。遇到未知语义原位报告。</summary>
    /// <param name="source">经专属投影或未经转换的原始节点。</param>
    /// <param name="options">当前严格模式及诊断选项。</param>
    /// <returns>编辑模型，无法保留数据语义时为空。</returns>
    private static MatrixObject? MapAdvancedMatrixCore(XElement source, ReportLoadOptions options)
    {
        // 旧模板可能只换了组件名称，仍使用历史扁平维度或普通矩阵描述符。
        if (source.Element("Rows") is null && source.Element("Columns") is null &&
            (source.Element("MatrixRows") is not null || source.Element("MatrixRow") is not null || source.Attribute("RowExpression") is not null))
            return MapMatrix(source, options);

        string? dataSource = NormalizeReference(GetString(source, "DataSource"));
        if (string.IsNullOrWhiteSpace(dataSource) || source.Elements("Rows").Count() != 1 || source.Elements("Columns").Count() != 1 ||
            source.Elements().Any(item => item.Name.LocalName is not ("Rows" or "Columns" or "TableColumn" or "TableRow")))
        {
            ReportUnsupported(source, options, "FRX_ADVMATRIX_STRUCTURE_UNSUPPORTED",
                "高级矩阵需要一个数据源、行列描述符树和单指标表格原型。未能识别的结构已跳过，请保留原模板。");
            return null;
        }

        var rowGroups = source.Element("Rows")!.Elements("Descriptor").ToArray();
        if (rowGroups.Length > 0 && GetBool(rowGroups[0], "Stepped", false) &&
            TryMapSteppedMatrix(source, options) is { } stepped) return stepped;
        if (source.Element("Columns")!.Elements("Descriptor").Skip(2).Any() &&
            TryMapMatrixComparison(source, dataSource, options) is { } comparison) return comparison;
        if (rowGroups.FirstOrDefault() is { } primary && primary.Elements("Descriptor").Skip(1).Any() &&
            primary.Elements("Descriptor").All(item => item.Attribute("Expression") is null))
            return MapAdvancedRowMeasures(source, rowGroups, dataSource, options);

        var rows = ReadAdvancedAxis(source.Element("Rows")!, dataSource, options);
        if (rows is null) return null;
        var columns = ReadAdvancedAxis(source.Element("Columns")!, dataSource, options);
        if (columns is null) return null;

        // 行描述符的深度决定左侧冻结列数，列描述符的深度决定上方重复行数。
        int left = rows.Length, top = columns.Length;
        int width = left + 1 + columns.Count(header => GetBool(header, "Totals", false));
        int height = top + 1 + rows.Count(header => GetBool(header, "Totals", false));
        var prototypes = source.Elements("TableRow").ToArray();
        if (prototypes.Length != height || source.Elements("TableColumn").Count() != width ||
            prototypes.Any(row => row.Elements("TableCell").Count() != width))
        {
            ReportUnsupported(source, options, "FRX_ADVMATRIX_GRID_UNSUPPORTED",
                "高级矩阵原型行列数与维度深度、明细和后置汇总不一致，不能确定指标单元格，已跳过该组件。");
            return null;
        }

        // 全部明细、小计和交叉总计必须使用同一聚合。不能把第二个指标或比较公式悄悄替换成首个指标。
        (MatrixAggregateKind Kind, string Field)? measure = null;
        string? listSum = ReadStaticListSum(source);
        bool projectedSum = false;
        foreach (var cell in prototypes.Skip(top).SelectMany(row => row.Elements("TableCell").Skip(left)))
        {
            var formula = GetString(cell, "Text")?.Trim();
            var current = ReadAdvancedMeasure(formula, dataSource);
            if (current is null && listSum is not null && formula?.StartsWith($"[{listSum}(", StringComparison.Ordinal) == true)
            {
                current = ReadAdvancedMeasure("[Sum" + formula[(listSum.Length + 1)..], dataSource);
                projectedSum = current is not null;
            }
            if (current is null || measure is not null && current != measure)
            {
                ReportUnsupported(cell, options, "FRX_ADVMATRIX_MEASURE_UNSUPPORTED",
                    "高级矩阵的所有数值格必须使用同一字段和聚合，暂不支持混合指标、交叉比较、自定义函数或空公式，已跳过该组件。");
                return null;
            }
            measure = current;
        }
        if (projectedSum)
            ReportUnsupported(source, options, "FRX_ADVMATRIX_STATIC_SUM",
                "已将完整的列表累加函数映射为矩阵内置求和，未执行脚本。另存后修改原函数不会改变已转换的聚合。");

        // 官方 SortByTotal 使用不带最外层方括号的聚合。只允许本矩阵已计算的那个指标。
        foreach (var header in rows.Concat(columns))
        {
            if (GetString(header, "SortByTotal") is not { Length: > 0 } sort) continue;
            string formula = sort.Trim();
            if (!formula.StartsWith('[')) formula = $"[{formula}]";
            if (ReadAdvancedMeasure(formula, dataSource) == measure)
                header.SetAttributeValue("ArtsReport.SortByTotal", true);
            else
                ReportUnsupported(source, options, "FRX_ADVMATRIX_SORT_UNSUPPORTED",
                    "高级矩阵按合计排序暂只支持首个指标的相同聚合与字段，已按原始维度值排序。");
        }
        if (source.Attribute("Layout") is not null && !IsWrappedAdvanced(source) || source.Attribute("Style") is not null && !HasExplicitAdvancedStyle(source) ||
            source.Attribute("ManualBuildEvent") is not null)
            ReportUnsupported(source, options, "FRX_ADVMATRIX_LAYOUT_UNSUPPORTED",
                "高级矩阵的专用分栏排布、主题和手工生成事件不能完整恢复，当前按已声明的表格原型排版。");
        if (source.Descendants().FirstOrDefault(node => node.Name.LocalName is "MatrixSortButton" or "MatrixCollapseButton") is { } button)
            ReportUnsupported(button, options, "FRX_ADVMATRIX_INTERACTION_UNSUPPORTED",
                "高级矩阵的排序与折叠按钮尚不能恢复，当前仅生成初始静态分组结果。");

        var normalized = new XElement("MatrixObject", source.Attributes(),
            new XElement("MatrixRows", rows), new XElement("MatrixColumns", columns),
            new XElement("MatrixCells", new XElement("Cell",
                new XAttribute("Expression", measure!.Value.Field), new XAttribute("Function", measure.Value.Kind))),
            source.Elements("TableColumn"), prototypes);
        // 原生汇总标签来自对应描述符。普通矩阵的静态表头原型仍可保留行列不同的标题。
        normalized.SetAttributeValue("TotalText", GetString(rows[0], "Label") ?? GetString(columns[0], "Label"));
        normalized.SetAttributeValue("SubtotalText", rows.Length > 1 ? GetString(rows[1], "Label") : null);
        normalized.SetAttributeValue("ColumnSubtotalText", columns.Length > 1 ? GetString(columns[1], "Label") : null);
        // 临时投影没有 XML 行号，来自普通矩阵兼容检查的诊断需要回指原始组件。
        var projected = new ReportLoadOptions { RestoreNativeCellPadding = options.RestoreNativeCellPadding };
        AttachMatrixProjectionContext(source, normalized);
        ResolveAdvancedRoleDefaults(normalized);
        normalized.AddAnnotation(new MatrixAdvancedOptions());
        var matrix = MapMatrix(normalized, projected);
        if (IsWrappedAdvanced(source))
        {
            matrix.Advanced = new() { Wrapped = true, WrappedGap = FromFastReportUnits(GetDouble(source, "WrappedGap", 0)) };
            matrix.HorizontalPagination = true;
        }
        foreach (var issue in projected.Diagnostics)
            ReportUnsupported(source, options, issue.Code, issue.Message);
        return matrix;
    }

    /// <summary>逐层读取唯一分组及可选的后置静态汇总。根层汇总是总计，后续层是各父级的小计。</summary>
    /// <param name="axis">原始 Rows 或 Columns 节点。</param>
    /// <param name="dataSource">本矩阵指定的数据源名称，字段引用不得越过该表。</param>
    /// <param name="options">接收诊断并决定是否立即拒绝。</param>
    /// <returns>按外层到内层排列的普通矩阵表头，无法保证分组结果时返回空引用。</returns>
    /// <exception cref="ReportTemplateSerializationException">严格模式发现不支持的维度行为。</exception>
    private static XElement[]? ReadAdvancedAxis(XElement axis, string dataSource, ReportLoadOptions options)
    {
        List<XElement> headers = [];
        var level = axis;
        do
        {
            var items = level.Elements().Take(3).ToArray();
            var total = items.ElementAtOrDefault(1);
            if (items.Length is 0 or > 2 || items.Any(item => item.Name != "Descriptor") ||
                !IsAdvancedField(GetString(items[0], "Expression"), dataSource) ||
                total is not null && (total.HasElements || !string.IsNullOrWhiteSpace(GetString(total, "Expression")) ||
                    string.IsNullOrWhiteSpace(GetString(total, "DisplayText")) || GetString(total, "DisplayText")!.Contains('[')))
            {
                ReportUnsupported(level, options, "FRX_ADVMATRIX_AXIS_UNSUPPORTED",
                    "高级矩阵每层仅允许一个字段分组和一个可选的后置静态汇总，暂不支持平行分支、计算标题或多指标轴，已跳过该组件。");
                return null;
            }

            foreach (var descriptor in items)
            {
                if (descriptor.Attributes().Any(a => a.Name.LocalName.StartsWith("TopN.", StringComparison.Ordinal)) ||
                    !string.IsNullOrWhiteSpace(GetString(descriptor, "Filter")) || !GetBool(descriptor, "Visible", true) ||
                    GetBool(descriptor, "Stepped", false))
                {
                    ReportUnsupported(descriptor, options, "FRX_ADVMATRIX_GROUP_UNSUPPORTED",
                        "高级矩阵的 TopN、维度过滤、隐藏分支和阶梯行改变数据范围或行结构，已跳过该组件。");
                    return null;
                }
                if (descriptor.Attributes().Any(a => a.Name.LocalName is not ("Name" or "Expression" or "DisplayText" or "Sort" or "SortByTotal" or "Visible" or "Stepped" or "Filter")) ||
                    descriptor == total && descriptor.Attribute("SortByTotal") is not null ||
                    descriptor == items[0] && !string.IsNullOrWhiteSpace(GetString(descriptor, "DisplayText")) ||
                    GetString(descriptor, "Sort") is not (null or "Ascending" or "Descending" or "None"))
                    ReportUnsupported(descriptor, options, "FRX_ADVMATRIX_HEADER_UNSUPPORTED",
                        "高级矩阵自定义标签和交互标题未完整恢复，当前按可识别的字段和方向排列。");
            }

            if (headers.Count > 1 && GetBool(headers[1], "Totals", false) != (total is not null))
            {
                ReportUnsupported(level, options, "FRX_ADVMATRIX_LEVEL_TOTALS_UNSUPPORTED",
                    "高级矩阵在同一轴上的内层小计开关需一致，无法保留不同层策略，已跳过该组件。");
                return null;
            }

            level = items[0];
            headers.Add(new XElement("Header", new XAttribute("Expression", GetString(level, "Expression")!.Trim()),
                OptionalAttribute("SortByTotal", GetString(level, "SortByTotal")),
                new XAttribute("Sort", GetString(level, "Sort") ?? "Ascending"), new XAttribute("Totals", total is not null),
                total is null ? null : new XAttribute("Label", GetString(total, "DisplayText")!)));
        } while (level.HasElements);
        return headers.ToArray();
    }

    /// <summary>仅识别完整的单一聚合表达式，不执行模板中的函数或脚本。</summary>
    /// <param name="text">值格中形如 [Sum([Sales.Amount])] 的原始公式。</param>
    /// <param name="dataSource">允许的字段来源。</param>
    /// <returns>支持的聚合和字段引用。Count 允许省略参数，其余不支持的表达式返回空。</returns>
    private static (MatrixAggregateKind Kind, string Field)? ReadAdvancedMeasure(string? text, string dataSource)
    {
        string value = text?.Trim() ?? "";
        int begin = value.IndexOf('(');
        if (begin < 2 || !value.StartsWith('[') || !value.EndsWith(")]", StringComparison.Ordinal)) return null;
        string function = value[1..begin].Trim().ToLowerInvariant();
        if (function is not ("sum" or "avg" or "average" or "count" or "min" or "max")) return null;
        string field = value[(begin + 1)..^2].Trim();
        if (!IsAdvancedField(field, dataSource) && !(function == "count" && field.Length == 0)) return null;
        return (MapAggregateKind(function), field);
    }

    /// <summary>只接受当前数据源的字段引用，禁止把多项运算或其他数据源误识别成本行字段。</summary>
    /// <param name="expression">待验证的分组表达式或聚合参数。</param>
    /// <param name="dataSource">矩阵绑定的原始数据源名。</param>
    /// <returns>表达式为单一带来源的字段引用时返回真。</returns>
    private static bool IsAdvancedField(string? expression, string dataSource)
    {
        string value = expression?.Trim() ?? "";
        if (!value.StartsWith('[') || !value.EndsWith(']')) return false;
        string inner = value[1..^1];
        return inner.StartsWith(dataSource + ".", StringComparison.OrdinalIgnoreCase) &&
               !inner.Contains('[') && !inner.Contains(']') && !string.IsNullOrWhiteSpace(inner[(dataSource.Length + 1)..]);
    }
}
