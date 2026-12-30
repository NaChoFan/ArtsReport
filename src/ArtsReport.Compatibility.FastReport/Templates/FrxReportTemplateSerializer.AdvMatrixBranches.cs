using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>识别两级阶梯行下的独立排名列轴或趋势、占比组合。先验证完整的每格公式，再把共用的原型投影为阶梯矩阵。</summary>
    /// <param name="source">未经改动的原始矩阵。</param>
    /// <param name="options">严格读取及诊断选项。</param>
    /// <returns>具备可重新计算的独立轴或图形定义的矩阵。未匹配的结构仍由常规诊断拒绝。</returns>
    private static MatrixObject? TryProjectAdvancedBranches(XElement source, ReportLoadOptions options)
    {
        var rows = source.Element("Rows")!.Elements().ToArray();
        var columns = source.Element("Columns")!.Elements().ToArray();
        bool ranked = columns.Length == 3 && columns[0].HasElements;
        bool trend = columns.Length == 2 && source.Descendants("SparklineObject").Any();
        if ((!ranked && !trend) || rows.Length != (ranked ? 2 : 3) || !GetBool(rows[0], "Stepped", false)
            || source.Attribute("ManualBuildEvent") is not null || GetString(source, "DataSource") is not { Length: > 0 } data
            || GetString(source, "Name") is not { Length: > 0 } name || rows[0].Elements().Count() != 1
            || rows[0].Element("Descriptor") is not { } child || child.HasElements
            || rows.Skip(1).Any(item => item.HasElements || item.Attribute("Expression") is not null)
            || rows.Concat(columns).Any(item => item.Name != "Descriptor")
            || source.Descendants("Descriptor").Any(item => item.Attribute("Filter") is not null)
            || trend && (GetDouble(rows[1], "RowSpan", 0) != 2 || rows[2].HasAttributes)
            || ranked && rows[1].Attribute("RowSpan") is not null
            || source.Elements().Any(item => item.Name.LocalName is not ("Rows" or "Columns" or "TableRow" or "TableColumn"))) return null;
        string? parentField = GetString(rows[0], "Expression"), childField = GetString(child, "Expression");
        if (!IsAdvancedField(parentField, data) || !IsAdvancedField(childField, data)
            || GetString(rows[0], "DisplayText") != $"{parentField} ([{name}.ItemCount])"
            || GetString(child, "DisplayText") != $"[{name}.RowNo]. {childField}"
            || rows[0].Attributes().Any(attribute => attribute.Name.LocalName is not ("Expression" or "DisplayText" or "SortToggledBy" or "Stepped"))
            || child.Attributes().Any(attribute => attribute.Name.LocalName is not ("Expression" or "DisplayText" or "Visible" or "VisibleToggledBy"))) return null;

        var controls = source.Descendants().Where(node => node.Name.LocalName is "MatrixSortButton" or "MatrixCollapseButton").ToArray();
        if (!ValidAdvancedButtons(source, controls) || child.Attribute("VisibleToggledBy") is null && !GetBool(child, "Visible", true)) return null;
        var rawGrid = new XElement(source);
        ResolveAdvancedRoleDefaults(rawGrid);
        var cells = rawGrid.Elements("TableRow").Select(row => row.Elements("TableCell").ToArray()).ToArray();
        if (cells.Length != 5 || cells.Any(row => row.Length != (ranked ? 7 : 3)) || rawGrid.Elements("TableColumn").Count() != cells[0].Length
            || cells.SelectMany(row => row).Any(cell => !HasSupportedNativeFormat(cell) || !HasSupportedMatrixFill(cell, MatrixStyleAttributes())
                || cell.Elements().Any(item => item.Name.LocalName is not ("MatrixSortButton" or "MatrixCollapseButton" or "SimpleProgressGauge" or "SparklineObject")))) return null;

        int first = ranked ? 2 : 1;
        string? formula = GetString(cells[first][1], "Text");
        if (ReadAdvancedMeasure(formula, data) is not { Kind: MatrixAggregateKind.Sum } measure) return null;
        var primary = ranked ? columns[0].Element("Descriptor") : columns[0];
        if (primary is null || primary.HasElements || GetString(primary, "Expression") is not { Length: > 0 } columnExpression
            || primary.Attributes().Any(attribute => attribute.Name.LocalName is not ("Expression" or "Sort" or "SortByTotal"))) return null;
        string[] keys = columnExpression.Split(" + \" \" + ", StringSplitOptions.None);
        if (keys.Length is < 1 or > 2 || keys.Any(key => !IsAdvancedField(key, data))) return null;
        string? sort = GetString(primary, "SortByTotal");
        string? resolvedMeasure = ResolveAdvancedSortField(source, data, measure.Field, sort);
        if (resolvedMeasure is null) return null;

        MatrixAdvancedOptions setup = new()
        {
            AllowSort = controls.Any(item => item.Name == "MatrixSortButton") || rows[0].Attribute("SortToggledBy") is not null,
            SortButtonName = GetString(rows[0], "SortToggledBy"),
            AllowRowCollapse = child.Attribute("VisibleToggledBy") is not null,
            CollapseChildren = !GetBool(child, "Visible", true), ShowItemCount = true, NumberChildren = true,
        };
        if (ranked)
        {
            if (!ReadRankedColumns(source, columns, data, name, sort, setup)
                || cells.Skip(first).SelectMany(row => row.Skip(1)).Any(cell => GetString(cell, "Text") != formula)
                || source.Descendants().Any(node => node.Name.LocalName is "SparklineObject" or "SimpleProgressGauge")) return null;
            // 并列排名保留次轴各级表头共有的底色。颜色不一致时不将某一个成员的样式强加给其他成员。
            static string? HeaderFill(XElement cell) =>
                NormalizeColor(GetString(cell, "Fill.Color") ?? GetString(cell, "Fill"), null);
            if (HeaderFill(cells[0][2]) is { } color
                && !color.Equals(HeaderFill(cells[1][1]), StringComparison.OrdinalIgnoreCase)
                && cells[1].Skip(2).Take(4).All(cell => color.Equals(HeaderFill(cell), StringComparison.OrdinalIgnoreCase)))
                setup.SecondaryHeaderBackground = color;
            // 排名外小计是次轴的第四个独立角色。其折叠按钮停靠在标题左边，留白不应继承主轴。
            setup.OtherHeaderPadding = ParseCellPadding(cells[1][5], options.RestoreNativeCellPadding);
        }
        else if (!ReadAdvancedGraphics(rawGrid, cells, formula!, measure.Field, setup)) return null;

        // 只把主轴的指标及尺寸输入标准角色读取器。独立轴在下一次排版时从过滤后的原始记录建立。
        // 原生按钮与文字共享单元格，其底边参与自动行高。转换成预览命令前先保留这个几何约束。
        foreach (var row in rawGrid.Elements("TableRow").Where(row => GetBool(row, "AutoSize", false)))
        {
            double bottom = row.Descendants().Where(item => item.Name.LocalName is "MatrixCollapseButton" or "MatrixSortButton")
                .Select(item => GetDouble(item, "Top", 0) + GetDouble(item, "Height", 0)).DefaultIfEmpty().Max();
            if (bottom > GetDouble(row, "MinHeight", 0)) row.SetAttributeValue("MinHeight", bottom);
        }
        RemoveAdvancedControls(rawGrid);
        var rowRoot = rawGrid.Element("Rows")!;
        var parent = rowRoot.Element("Descriptor")!;
        parent.SetAttributeValue("DisplayText", null);
        parent.Element("Descriptor")!.SetAttributeValue("DisplayText", null);
        parent.Element("Descriptor")!.SetAttributeValue("Visible", null);
        rowRoot.Elements().Skip(2).Remove();
        rowRoot.Elements().Last().SetAttributeValue("RowSpan", null);
        var descriptor = new XElement(primary);
        descriptor.SetAttributeValue("Expression", keys[0]);
        if (!string.IsNullOrWhiteSpace(sort)) descriptor.SetAttributeValue("SortByTotal", formula![1..^1]);
        rawGrid.Element("Columns")!.ReplaceNodes(descriptor, new XElement(columns[^1]));
        if (ranked)
        {
            rawGrid.Elements("TableColumn").Skip(2).Take(4).Remove();
            foreach (var row in cells) foreach (var cell in row.Skip(2).Take(4)) cell.Remove();
            // 动态成员沿用下层标题的字体及留白。上层分支为折叠按钮预留的空间不能重复计入每一列。
            cells[1][1].SetAttributeValue("Text", keys[0]);
            cells[0][1].ReplaceWith(cells[1][1]);
            rawGrid.Elements("TableRow").ElementAt(1).Remove();
            cells[0][0].SetAttributeValue("RowSpan", null);
            cells[0][^1].SetAttributeValue("RowSpan", null);
        }
        else
        {
            cells[2][1].RemoveNodes();
            cells[2][1].SetAttributeValue("Text", formula);
            cells[4][0].ReplaceWith(new XElement(cells[3][0]));
            cells[4][2].ReplaceWith(new XElement(cells[3][2]));
            rawGrid.Elements("TableRow").ElementAt(3).Remove();
            rawGrid.Elements("TableRow").Last().Elements("TableCell").Attributes("RowSpan").Remove();
        }
        var matrix = MapProjectedAdvancedMatrix(source, rawGrid, options);
        if (matrix is null) return null;
        matrix.Advanced = setup;
        matrix.ColumnExpression = matrix.ColumnDimensions[0].Expression = NormalizeLocalExpression(source, columnExpression)!;
        matrix.ValueExpression = NormalizeLocalExpression(source, resolvedMeasure);
        matrix.HorizontalPagination = true;
        return matrix;
    }

    /// <summary>核对列排序是否引用同一求和字段或字典中该字段的完整计算式。计算列别名还原为实际内部名称。</summary>
    /// <param name="source">含字典上下文的源矩阵。</param>
    /// <param name="data">当前数据源。</param>
    /// <param name="field">带方括号的求和字段。</param>
    /// <param name="sort">可选的列排序表达式。</param>
    /// <returns>按内部名规范化后的字段；排序公式不一致或字段歧义时为空。</returns>
    private static string? ResolveAdvancedSortField(XElement source, string data, string field, string? sort)
    {
        string key = field[(data.Length + 2)..^1];
        var fields = source.Document?.Root?.Element("Dictionary")?.Descendants().Where(node => GetString(node, "Name") == data)
            .SelectMany(node => node.Elements("Column")).Where(node => GetString(node, "Name") == key || GetString(node, "Alias") == key).ToArray() ?? [];
        if (fields.Length > 1) return null;
        var definition = fields.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(sort) && sort != $"Sum({field})" &&
            (definition is null || !GetBool(definition, "Calculated", false) || GetString(definition, "Expression") is not { Length: > 0 } formula
                || sort != $"Sum({formula})")) return null;
        return definition is not null && GetString(definition, "Name") is { Length: > 0 } actual ? $"[{data}.{actual}]" : field;
    }

    /// <summary>核对排名列的动态分组、组内小计、其他成员及其他小计的显式引用。禁止把任意平行树误投影为排名。</summary>
    /// <param name="source">当前矩阵节点。</param>
    /// <param name="columns">原始列树最上层的三个描述符。</param>
    /// <param name="data">当前数据源。</param>
    /// <param name="name">矩阵名，用于校验分组数量占位符。</param>
    /// <param name="sort">主轴已验证的聚合排序表达式。</param>
    /// <param name="setup">接收可保存的显示选项。</param>
    /// <returns>所有原型均符合已实现语义时返回真。</returns>
    private static bool ReadRankedColumns(XElement source, XElement[] columns, string data, string name, string? sort, MatrixAdvancedOptions setup)
    {
        var members = columns[1].Elements().ToArray();
        if (columns[0].Elements().Count() != 1 || members.Length != 4 || members.Any(member => member.Name != "Descriptor" || member.HasElements)
            || columns.Any(item => item.Attributes().Any(attribute => attribute.Name != "DisplayText"))
            || GetString(columns[0], "DisplayText") is not { Length: > 0 } first || first.Contains('[')
            || GetString(columns[1], "DisplayText") is not { Length: > 0 } second || second.Contains('[')
            || GetString(members[0], "Expression") is not { } expression || !IsAdvancedField(expression, data)
            || GetString(members[0], "SortByTotal") != sort || GetString(members[0], "Sort") != "Descending"
            || GetNullableInt(members[0], "TopN.Count") is not (>= 1 and <= 10000) ||
            members[0].Attributes().Any(attribute => attribute.Name.LocalName is not ("Expression" or "Visible" or "VisibleToggledBy" or "Sort"
                or "SortByTotal" or "TopN.Count" or "TopN.Total.Name" or "TopN.Others.Name" or "TopN.OthersTotal.Name"))
            || members.Skip(1).Any(member => member.Attributes().Any(attribute => attribute.Name.LocalName is not ("Name" or "DisplayText" or "Visible" or "VisibleToggledBy")))
            || GetString(members[1], "DisplayText") != GetString(columns[2], "DisplayText")
            || members[1].Attribute("VisibleToggledBy") is not null || members[3].Attribute("VisibleToggledBy") is not null
            || (members[0].Attribute("VisibleToggledBy") is null) != (members[2].Attribute("VisibleToggledBy") is null)
            || members.Skip(1).Select(member => GetString(member, "Name")).Distinct(StringComparer.Ordinal).Count() != 3) return false;
        int position = 1;
        foreach (var target in new[] { "TopN.Total.Name", "TopN.Others.Name", "TopN.OthersTotal.Name" })
            if (GetString(members[0], target) is not { Length: > 0 } reference || GetString(members[position++], "Name") != reference) return false;
        string suffix = $" ([{name}.ItemCount])";
        if (GetString(members[3], "DisplayText") is not { } title || !title.EndsWith(suffix, StringComparison.Ordinal) ||
            title[..^suffix.Length].Contains('[') || members[2].Attribute("DisplayText") is not null) return false;
        setup.SecondaryExpression = NormalizeLocalExpression(source, expression);
        setup.PrimaryTitle = first;
        setup.SecondaryTitle = second;
        setup.TopCount = GetNullableInt(members[0], "TopN.Count")!.Value;
        setup.ShowTopItems = GetBool(members[0], "Visible", true);
        setup.ShowTopTotal = GetBool(members[1], "Visible", true);
        setup.ShowOtherItems = GetBool(members[2], "Visible", true);
        setup.ShowOtherTotal = GetBool(members[3], "Visible", true);
        setup.OtherTitle = title[..^suffix.Length];
        setup.AllowColumnCollapse = members[0].Attribute("VisibleToggledBy") is not null;
        return true;
    }

    /// <summary>核对值列表、按列百分比及总计格。只支持以同一主指标为来源的直线趋势和零至一进度条。</summary>
    /// <param name="grid">带完整五行原型的矩阵。</param>
    /// <param name="cells">按行组织的设计格。</param>
    /// <param name="formula">同一矩阵的主求和表达式。</param>
    /// <param name="field">求和引用的字段。</param>
    /// <param name="setup">接收趋势及占比配置。</param>
    /// <returns>已完整验证图形数据及可恢复参数时为真。</returns>
    private static bool ReadAdvancedGraphics(XElement grid, XElement[][] cells, string formula, string field, MatrixAdvancedOptions setup)
    {
        if (grid.Descendants("SimpleProgressGauge").Count() != 1 || grid.Descendants("SparklineObject").Count() != 1
            || cells[2][1].Element("SimpleProgressGauge") is not { } gauge || gauge.HasElements
            || GetDouble(gauge, "Minimum", 0) != 0 || GetDouble(gauge, "Maximum", 100) != 1 || GetString(gauge, "Dock") != "Fill"
            || cells[3][1].Element("SparklineObject") is not { } graph || GetString(graph, "Dock") != "Fill"
            || graph.Elements().Any(item => item.Name != "MSChartSeries" || item.HasAttributes || item.HasElements)
            || graph.Attributes().Any(attr => attr.Name.LocalName is not ("Name" or "Width" or "Height" or "Dock" or "ChartData"))
            || gauge.Attributes().Any(attr => attr.Name.LocalName is not ("Name" or "Width" or "Height" or "Dock" or "Border.Color"
                or "Minimum" or "Maximum" or "Value" or "Scale.Font" or "Pointer.Fill.Color" or "Pointer.Height" or "Pointer.Width" or "Label.Text" or "Label.Font"))
            || GetString(cells[2][1], "Text") != $"[PercentOfColumnTotal({formula[1..^1]})]"
            || GetString(cells[3][1], "Text") != $"[ValuesList({field})]"
            || new[] { cells[1][2], cells[2][2], cells[3][2], cells[4][1] }.Any(cell => GetString(cell, "Text") != formula)
            || GetDouble(cells[3][2], "RowSpan", 1) != 2 || !string.IsNullOrEmpty(GetString(cells[4][2], "Text"))) return false;
        setup.ShowTrend = true;
        setup.ShowProgress = true;
        setup.ProgressColor = NormalizeColor(GetString(gauge, "Pointer.Fill.Color"), null) ?? setup.ProgressColor;
        setup.TrendHeight = FromFastReportUnits(GetDouble(grid.Elements("TableRow").ElementAt(3), "Height", 0));
        return double.IsFinite(setup.TrendHeight) && setup.TrendHeight > 0 && HasLineTrend(graph);
    }
}
