using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>拆分共用一列的两层阶梯行，先按普通原型读取，再在布局阶段恢复父组在前的显示次序。</summary>
    /// <param name="source">包含单层列维度、两层行和可选总计的原生高级矩阵。</param>
    /// <param name="options">向原始位置反馈无法恢复的交互、格式和行为。</param>
    /// <returns>可计算两级分组的矩阵。分支、隐藏行和拓展的层级结构交回常规诊断。</returns>
    private static MatrixObject? TryMapSteppedMatrix(XElement source, ReportLoadOptions options)
    {
        var groups = source.Element("Rows")!.Elements().ToArray();
        var columns = source.Element("Columns")!.Elements().ToArray();
        var rows = source.Elements("TableRow").ToArray();
        var children = groups[0].Elements().ToArray();
        if (groups.Length > 2 || children.Length != 1 || children[0].Name != "Descriptor" ||
            children[0].HasElements || !GetBool(children[0], "Visible", true) ||
            GetBool(children[0], "Stepped", false) || columns.Length is < 1 or > 2 ||
            columns.Any(item => item.HasElements) || rows.Length != groups.Length + 2 ||
            source.Elements("TableColumn").Count() != columns.Length + 1 ||
            rows.Any(row => row.Elements("TableCell").Count() != columns.Length + 1)) return null;

        var copy = new XElement(source);
        ResolveAdvancedRoleDefaults(copy);
        var parent = copy.Element("Rows")!.Element("Descriptor")!;
        var child = parent.Element("Descriptor")!;
        parent.SetAttributeValue("Stepped", null);
        bool month = GetString(child, "DisplayText") == $"[MonthName({GetString(child, "Expression")})]";
        if (month) child.SetAttributeValue("DisplayText", null);
        // 二级分组原型中的父行对应子级之后的小计，动态数值仍从原始数据合并，避免对均值求和。
        parent.Add(new XElement("Descriptor", new XAttribute("DisplayText", "小计")));
        var first = copy.Element("TableColumn")!;
        first.AddAfterSelf(new XElement(first));
        var grid = copy.Elements("TableRow").ToArray();
        for (int i = 0; i < grid.Length; i++)
        {
            var label = grid[i].Element("TableCell")!;
            if (i == 2) label.AddBeforeSelf(new XElement("TableCell"));
            else label.AddAfterSelf(new XElement("TableCell"));
        }
        grid[1].Remove();
        grid[2].AddAfterSelf(grid[1]);
        var matrix = MapProjectedAdvancedMatrix(source, copy, options);
        if (matrix is null) return null;
        matrix.SteppedRows = true;
        matrix.ShowChildMonthNames = month;
        matrix.MergeRowHeaders = false;
        return matrix;
    }

    /// <summary>识别列维度之后的静态比较列。限制为每行使用同一主指标和同一比较式，保留独立的数值格式。</summary>
    /// <param name="source">原始高级矩阵组件。</param>
    /// <param name="dataSource">用于核实主指标和比较函数引用的一致性。</param>
    /// <param name="options">原始导入策略。</param>
    /// <returns>包含附加列规则的矩阵。无法可靠识别则交回原轴结构检查。</returns>
    private static MatrixObject? TryMapMatrixComparison(XElement source, string dataSource, ReportLoadOptions options)
    {
        var axis = source.Element("Columns")!.Elements().ToArray();
        var rows = source.Elements("TableRow").Select(row => row.Elements("TableCell").ToArray()).ToArray();
        var widths = source.Elements("TableColumn").ToArray();
        if (rows.Length is < 2 or > 3 || rows.Any(row => row.Length != axis.Length + 1) ||
            widths.Length != axis.Length + 1 || source.Element("Rows")!.Elements().Any(item => item.HasElements) ||
            axis.Any(item => item.Name != "Descriptor" || item.HasElements) ||
            axis.Skip(1).Any(item => item.Attributes().Any(a => a.Name != "DisplayText"))) return null;
        var measure = GetString(rows[1][1], "Text")?.Trim();
        if (ReadAdvancedMeasure(measure, dataSource) is null) return null;

        var prototypes = source.Elements("TableRow").Select(row => MapTableRow(row, options.RestoreNativeCellPadding)).ToArray();
        List<MatrixColumnComparison> comparisons = [];
        for (int i = 2; i <= axis.Length; i++)
        {
            string? formula = GetString(rows[1][i], "Text");
            if (GetString(axis[i - 1], "DisplayText") is not { Length: > 0 } title || title.Contains('[') ||
                rows.Skip(1).Any(row => GetString(row[i], "Text") != formula || !HasSupportedNativeFormat(row[i]) ||
                    row[i].HasElements || ReadValueFormat(row[i]) is not null) ||
                ParseColumnComparison(formula, measure![1..^1]) is not { } comparison) return null;

            comparison.Title = title;
            comparison.Size = ReadMatrixSize(widths[i], true);
            comparison.Header = prototypes[0].Cells[i];
            comparison.Detail = prototypes[1].Cells[i];
            comparison.Total = prototypes.ElementAtOrDefault(2)?.Cells[i];
            comparisons.Add(comparison);
        }
        var copy = new XElement(source);
        ResolveAdvancedRoleDefaults(copy);
        copy.Element("Columns")!.Elements().Skip(1).Remove();
        copy.Elements("TableColumn").Skip(2).Remove();
        foreach (var row in copy.Elements("TableRow")) row.Elements("TableCell").Skip(2).Remove();
        var matrix = MapProjectedAdvancedMatrix(source, copy, options);
        if (matrix is null) return null;
        matrix.ColumnComparisons = comparisons;
        return matrix;
    }

    /// <summary>只接受相邻首列对、末列对或两个显式整数键的差额和比率。不会求值源模板提供的其他代码。</summary>
    /// <param name="formula">完整单元格公式，含外层方括号。</param>
    /// <param name="measure">已验证的标准聚合调用，如 Sum([Sales.Amount])。</param>
    /// <returns>比较操作和列选择，无法识别时返回空。</returns>
    private static MatrixColumnComparison? ParseColumnComparison(string? formula, string measure)
    {
        if (formula is null) return null;
        foreach (string op in new[] { "-", "/" })
        {
            var result = new MatrixColumnComparison { Ratio = op == "/" };
            if (formula == $"[NextColumn({measure}) {op} FirstColumn()]") return result;
            if (formula == $"[LastColumn({measure}) {op} PreviousColumn()]")
            {
                result.UseLastPair = true;
                return result;
            }
            const string prefix = "[SpecificColumn(";
            string center = $", {measure}) {op} SpecificColumn(";
            if (!formula.StartsWith(prefix, StringComparison.Ordinal) || !formula.EndsWith(")]", StringComparison.Ordinal)) continue;
            var parts = formula[prefix.Length..^2].Split(center, StringSplitOptions.None);
            if (parts.Length != 2 || parts.Any(key => key.Length == 0 || !key.All(char.IsAsciiDigit))) continue;
            result.TargetKey = parts[0];
            result.BaselineKey = parts[1];
            return result;
        }
        return null;
    }

    /// <summary>将只在内存中调整的网格交由同一高级矩阵检查，所有诊断回指原文件的组件。</summary>
    /// <param name="source">包含真实行号的原始组件。</param>
    /// <param name="projected">去除扩展排版后的网格，剩下的公式仍须通过标准检查。</param>
    /// <param name="options">保留严格导入和原生内边距配置。</param>
    /// <returns>同一矩阵模型或无法保真时的空引用。</returns>
    private static MatrixObject? MapProjectedAdvancedMatrix(XElement source, XElement projected, ReportLoadOptions options)
    {
        var local = new ReportLoadOptions { RestoreNativeCellPadding = options.RestoreNativeCellPadding };
        AttachMatrixProjectionContext(source, projected);
        var matrix = MapAdvancedMatrix(projected, local);
        foreach (var issue in local.Diagnostics) ReportUnsupported(source, options, issue.Code, issue.Message);
        return matrix;
    }

    /// <summary>内存投影保留设计器显式表名策略和有效源名称。包含点号的表名也应按原模板最长匹配规则解析。</summary>
    /// <param name="source">原始矩阵，对应的文档保留本次载入策略。</param>
    /// <param name="projection">尚未归属其他文档的投影节点，不修改原 XML。</param>
    private static void AttachMatrixProjectionContext(XElement source, XElement projection)
    {
        var document = new XDocument(projection);
        if (source.Document?.Annotation<FrxReportTemplateSerializer>() is { } serializer) document.AddAnnotation(serializer);
        if (source.Document?.Annotation<HashSet<string>>() is { } names) document.AddAnnotation(names);
    }

    /// <summary>将比较列的计算规则和原型格式独立写入产品 FRX 扩展，重开后仍基于新数据计算。</summary>
    /// <param name="item">按输出顺序保存的单项规则。</param>
    /// <returns>附加列的定义，不保存运行时数据。</returns>
    private static XElement WriteMatrixComparison(MatrixColumnComparison item) => new("ArtsReport.ColumnComparison",
        new XAttribute("Title", item.Title), new XAttribute("Ratio", item.Ratio), new XAttribute("UseLastPair", item.UseLastPair),
        string.IsNullOrEmpty(item.TargetKey) ? null : new XAttribute("TargetKey", item.TargetKey),
        string.IsNullOrEmpty(item.BaselineKey) ? null : new XAttribute("BaselineKey", item.BaselineKey),
        item.Size is null ? null : WriteMatrixSize("Size", item.Size),
        item.Header is null ? null : new XElement("Header", CreateTableCellElement(item.Header, null)),
        item.Detail is null ? null : new XElement("Detail", CreateTableCellElement(item.Detail, null)),
        item.Total is null ? null : new XElement("Total", CreateTableCellElement(item.Total, null)));

    /// <summary>读取已保存的比较列规则。共用现有表格单元格格式读写，不执行原始公式。</summary>
    /// <param name="item">附加列定义。</param>
    /// <returns>程序可继续编辑的比较列。</returns>
    private static MatrixColumnComparison ReadMatrixComparison(XElement item) => new()
    {
        Title = GetString(item, "Title") ?? string.Empty, Ratio = GetBool(item, "Ratio", false),
        UseLastPair = GetBool(item, "UseLastPair", false),
        TargetKey = (string?)item.Attribute("TargetKey"), BaselineKey = (string?)item.Attribute("BaselineKey"),
        Size = item.Element("Size") is { } size ? ReadMatrixSize(size, false) : null,
        Header = item.Element("Header") is { } header ? MapTableRow(header).Cells.FirstOrDefault() : null,
        Detail = item.Element("Detail") is { } detail ? MapTableRow(detail).Cells.FirstOrDefault() : null,
        Total = item.Element("Total") is { } total ? MapTableRow(total).Cells.FirstOrDefault() : null,
    };
}
