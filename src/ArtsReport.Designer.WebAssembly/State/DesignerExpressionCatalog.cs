using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>生成设计期表达式候选项，不查询数据库、不执行模板脚本。</summary>
public static class DesignerExpressionCatalog
{
    /// <summary>矩阵正文条件只提供当前矩阵三成员、参数和基础布尔/空值示例；不借Host/Own字段、页码或普通汇总候选。</summary>
    /// <param name="report">仅枚举参数声明的模板。</param>
    /// <param name="matrixName">当前矩阵内部名，候选不代表名称或完整运行已校验通过。</param>
    /// <returns>待作者插入并完整预览的候选，不读取聚合结果。</returns>
    public static IReadOnlyList<DesignerExpressionItem> BuildMatrixCondition(ReportDocument report, string matrixName)
    {
        List<DesignerExpressionItem> items = Build(report, null).Where(item => item.Category == "参数").ToList();
        foreach ((string member, string help) in DesignerMatrixConditionVariables.Members)
            items.Add(new("矩阵变量", member, $"{matrixName}.{member}", help));
        items.Add(new("矩阵别名", "Value", "Value", "仅矩阵正文聚合帧内等同 AggregateValue，不能用作普通字段"));
        items.Add(new("函数", "IsNull", $"IsNull({matrixName}.AggregateValue)", "判断聚合值为空，不读取普通当前行"));
        items.Add(new("常量", "true", "true", "布尔真")); items.Add(new("常量", "false", "false", "布尔假；也是有效条件结果"));
        return items;
    }

    /// <summary>按运行时唯一短名规则生成字段引用；重名叶字段必须使用完整路径。</summary>
    /// <param name="source">字段所属数据源，用于判断短名歧义。</param>
    /// <param name="field">已选择的字段定义。</param>
    /// <returns>可插入组件或编辑器的完整字段表达式，不使用显示别名。</returns>
    public static string FieldSnippet(ReportDataSource source, ReportDataField field)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(field);
        bool ambiguous = source.Fields.Count(item => item.Enabled && string.Equals(item.Name, field.Name, StringComparison.OrdinalIgnoreCase)) > 1;
        string path = ambiguous && !string.IsNullOrWhiteSpace(field.Path) ? field.Path.Trim() : field.Name;
        return FieldReference(source.Name, path);
    }

    /// <summary>字段来源始终写入表达式。无明确来源的空白组件留空，避免生成会读错表的占位引用。</summary>
    internal static string FieldReference(string? sourceName, string path) =>
        ReportFieldReference.CanQualifySource(sourceName) ? $"[{sourceName}.{path}]" : string.Empty;

    /// <summary>仅列出当前带绑定源的启用字段，避免把其他源的同名字段误绑定到当前行。</summary>
    public static IReadOnlyList<DesignerExpressionItem> Build(ReportDocument report, string? dataSourceName)
    {
        List<DesignerExpressionItem> items = [];
        ReportDataSource? source = string.IsNullOrWhiteSpace(dataSourceName) ? null : report.DataSources.FirstOrDefault(item => item.Enabled &&
            string.Equals(item.Name, dataSourceName, StringComparison.OrdinalIgnoreCase));
        if (source is not null && ReportFieldReference.CanQualifySource(source.Name))
        {
            foreach (ReportDataField field in source.Fields.Where(field => field.Enabled))
            {
                // 不同嵌套对象可以具有同名叶字段；运行时只为唯一短名建立别名，候选必须遵循同一规则。
                bool ambiguous = source.Fields.Count(item => item.Enabled && string.Equals(item.Name, field.Name, StringComparison.OrdinalIgnoreCase)) > 1;
                string path = ambiguous && !string.IsNullOrWhiteSpace(field.Path) ? field.Path.Trim() : field.Name;
                items.Add(new("字段", !string.IsNullOrEmpty(field.DisplayName) ? $"{field.DisplayName} ({field.Name})" : field.Name,
                    FieldSnippet(source, field), $"{source.Alias ?? source.Name} · {field.DataType}" + (ambiguous ? $" · {path}" : string.Empty)));
            }
        }
        // 结构无效时不列部分参数或任挑重名定义；字段/系统示例仍可展示，结构原因由引用面板说明。
        DesignerParameterSchema.TryRead(report, out var parameters);
        foreach (var entry in parameters)
            items.Add(new("参数", !string.IsNullOrEmpty(entry.Parameter.DisplayName) ? $"{entry.Parameter.DisplayName} ({entry.FullName})" : entry.FullName,
                $"[Parameters.{entry.FullName}]", entry.Parameter.DataType));
        foreach ((string name, string help) in new[] { ("Page", "逻辑页码"), ("Page#", "物理页序"), ("TotalPages", "总页数"), ("PageNofM", "Page N of M") })
            items.Add(new("系统变量", name, $"[{name}]", help));
        string amount = FieldReference(source?.Name, "Amount");
        string text = FieldReference(source?.Name, "Name");
        foreach ((string name, string snippet, string help) in new[] {
            ("Sum", $"Sum({amount})", "当前汇总范围求和，请指定数值字段"),
            ("Count", "Count()", "当前汇总范围记录数"),
            ("Avg", $"Avg({amount})", "当前汇总范围平均值"),
            ("Min", $"Min({amount})", "当前汇总范围最小值"),
            ("Max", $"Max({amount})", "当前汇总范围最大值"),
            ("FormatNumber", amount.Length == 0 ? "FormatNumber()" : $"FormatNumber({amount}, 2)", "按当前区域显示数字，第二个参数指定小数位数，可省略"),
            ("Upper", $"Upper({text})", "转换为大写，请指定文本字段"),
            ("Lower", $"Lower({text})", "转换为小写"),
            ("Len", $"Len({text})", "文本长度"),
            ("IsNull", $"IsNull({text})", "判断空值") })
            items.Add(new("函数", name, snippet, help));
        return items;
    }
}

/// <summary>表达式编辑器中的一个可检索候选项。</summary>
/// <param name="Category">字段、参数、变量或函数分类。</param>
/// <param name="Name">显示名称。</param>
/// <param name="Snippet">插入到表达式的实际内容。</param>
/// <param name="Description">上下文说明。</param>
public sealed record DesignerExpressionItem(string Category, string Name, string Snippet, string Description);
