using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 在布局规划前计算数据源中的派生字段，使过滤、排序、分组和所有组件读取相同结果。
/// </summary>
internal static partial class CalculatedFieldProcessor
{
    /// <summary>计算运行上下文内所有已声明的计算字段。</summary>
    public static void Apply(IReadOnlyList<ReportDataSource> sources, ReportLayoutOptions options)
    {
        if (options.EvaluateExpression is null) return;

        ReportDataRow? previousRow = options.ExecutionContext.CurrentRow;
        string? previousDataSourceName = options.ExecutionContext.CurrentDataSourceName;
        try
        {
            foreach (ReportDataSource source in sources)
            {
                if (!options.ExecutionContext.TryGetTable(source.Name, out ReportDataTable? table) || table is null) continue;
                options.ExecutionContext.CurrentDataSourceName = source.Name;
                List<ReportDataField> orderedFields = OrderFields(source);
                foreach (ReportDataRow row in table.Rows)
                {
                    options.ExecutionContext.CurrentRow = row;
                    foreach (ReportDataField field in orderedFields)
                    {
                        row.Set(field.Name, options.EvaluateExpression(field.Expression!, options.ExecutionContext));
                    }
                }
            }
        }
        finally
        {
            options.ExecutionContext.CurrentRow = previousRow;
            options.ExecutionContext.CurrentDataSourceName = previousDataSourceName;
        }
    }

    /// <summary>按表达式中的字段引用执行拓扑排序，并拒绝循环引用。</summary>
    /// <param name="source">当前计算字段所在的数据源，只在本源的计算列间建立依赖。</param>
    /// <returns>被依赖字段排在引用者之前的计算列列表，同级沿用声明顺序。</returns>
    /// <exception cref="InvalidOperationException">字段直接或间接依赖自身时中止当前准备。</exception>
    private static List<ReportDataField> OrderFields(ReportDataSource source)
    {
        Dictionary<string, ReportDataField> calculated = source.Fields
            .Where(field => !string.IsNullOrWhiteSpace(field.Name) && !string.IsNullOrWhiteSpace(field.Expression))
            .ToDictionary(field => field.Name, StringComparer.OrdinalIgnoreCase);
        List<ReportDataField> result = [];
        HashSet<string> visiting = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);

        foreach (ReportDataField field in calculated.Values) Visit(field);
        return result;

        // 深度优先处理依赖，只有完整走完所有依赖才把字段加入结果。
        void Visit(ReportDataField field)
        {
            if (visited.Contains(field.Name)) return;
            if (!visiting.Add(field.Name))
            {
                throw new InvalidOperationException($"数据源“{source.Name}”的计算字段存在循环引用：{field.Name}。");
            }

            // 只检查代码区，字段名出现在文字或注释中不构成依赖。源名按完整前缀识别，保留含点号的列路径。
            ReportTextExpressionParser.RewriteCode(field.Expression!, code =>
            {
                foreach (Match match in FieldReferenceRegex().Matches(code))
                {
                    string name = BandRowProcessor.NormalizeField(match.Value, source.Name);
                    if (calculated.TryGetValue(name, out ReportDataField? dependency)) Visit(dependency);
                }
                return code;
            });

            visiting.Remove(field.Name);
            visited.Add(field.Name);
            result.Add(field);
        }
    }

    /// <summary>匹配代码区中最内层的字段引用，列名是否合法由当前表的实际计算列字典决定。</summary>
    /// <returns>允许中文及带点号、连接符的源名和字段名的方括号匹配器。</returns>
    [GeneratedRegex(@"\[[^\[\]\r\n]+\]")]
    private static partial Regex FieldReferenceRegex();
}
