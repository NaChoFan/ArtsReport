using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 负责在布局前对数据带行执行组合过滤和多字段稳定排序。
/// </summary>
internal static class BandRowProcessor
{
    private static readonly string[] ComparisonOperators = [">=", "<=", "!=", "==", ">", "<"];

    /// <summary>按报表带配置返回处理后的行，不修改原始数据表。</summary>
    public static IEnumerable<ReportDataRow> Process(ReportBand band, IEnumerable<ReportDataRow> rows, ReportExecutionContext context)
    {
        IEnumerable<ReportDataRow> result = string.IsNullOrWhiteSpace(band.FilterExpression)
            ? rows
            : rows.Where(row => Matches(row, band.FilterExpression, context, band.DataSourceName));
        List<ReportSortDefinition> sorts = GetEffectiveSorts(band);
        IOrderedEnumerable<ReportDataRow>? ordered = null;
        foreach (ReportSortDefinition sort in sorts)
        {
            string field = NormalizeField(sort.Expression, band.DataSourceName);
            Func<ReportDataRow, object?> keySelector = row => ResolveField(row, field, context, band.DataSourceName);
            ordered = ordered is null
                ? sort.Direction == ReportSortDirection.Descending
                    ? result.OrderByDescending(keySelector, ReportValueComparer.Instance)
                    : result.OrderBy(keySelector, ReportValueComparer.Instance)
                : sort.Direction == ReportSortDirection.Descending
                    ? ordered.ThenByDescending(keySelector, ReportValueComparer.Instance)
                    : ordered.ThenBy(keySelector, ReportValueComparer.Instance);
        }

        IEnumerable<ReportDataRow> processed = ordered ?? result;
        return band.MaxRows > 0 ? processed.Take(band.MaxRows) : processed;
    }

    internal static List<ReportSortDefinition> GetEffectiveSorts(ReportBand band)
    {
        List<ReportSortDefinition> configured = band.Sorts
            .Where(sort => sort.Direction != ReportSortDirection.None && !string.IsNullOrWhiteSpace(sort.Expression))
            .ToList();
        if (configured.Count > 0) return configured;
        return band.SortDirection == ReportSortDirection.None || string.IsNullOrWhiteSpace(band.SortExpression)
            ? []
            : [new ReportSortDefinition { Expression = band.SortExpression, Direction = band.SortDirection }];
    }

    private static bool Matches(ReportDataRow row, string expression, ReportExecutionContext context, string? dataSourceName)
    {
        var (operation, value, rightValue) = SplitFilter(expression);
        if (operation == "||") return Matches(row, value, context, dataSourceName) || Matches(row, rightValue!, context, dataSourceName);
        if (operation == "&&") return Matches(row, value, context, dataSourceName) && Matches(row, rightValue!, context, dataSourceName);
        if (operation == "!") return !Matches(row, value, context, dataSourceName);
        if (operation is not null)
        {
            object? left = ParseOperand(row, value, context, dataSourceName);
            object? right = ParseOperand(row, rightValue!, context, dataSourceName);
            int comparison = ReportValueComparer.Instance.Compare(left, right);
            return operation switch
            {
                "==" => comparison == 0, "!=" => comparison != 0,
                ">" => comparison > 0, ">=" => comparison >= 0,
                "<" => comparison < 0, "<=" => comparison <= 0, _ => false,
            };
        }
        if (bool.TryParse(value, out bool boolean)) return boolean;
        object? fieldValue = ResolveField(row, NormalizeField(value, dataSourceName), context, dataSourceName);
        return fieldValue is bool fieldBoolean ? fieldBoolean : true;
    }

    /// <summary>运行和设计期共用原有受限分支顺序；不是C#解析器，不改变引号/括号的历史政策。</summary>
    private static (string? Operation, string Left, string? Right) SplitFilter(string expression)
    {
        string value = TrimOuterParentheses(expression.Trim());
        int index = FindTopLevel(value, "||");
        if (index >= 0) return ("||", value[..index], value[(index + 2)..]);
        index = FindTopLevel(value, "&&");
        if (index >= 0) return ("&&", value[..index], value[(index + 2)..]);
        if (value.StartsWith('!') && !value.StartsWith("!=", StringComparison.Ordinal)) return ("!", value[1..], null);
        foreach (string operation in ComparisonOperators)
        {
            index = FindTopLevel(value, operation);
            if (index > 0) return (operation, value[..index], value[(index + operation.Length)..]);
        }
        return (null, value, null);
    }

    /// <summary>只发现所有潜在分支的字段，不根据短路结果漏查右分支；不取行值或执行表达式。</summary>
    internal static IEnumerable<string> GetFilterFieldPaths(string expression, string? dataSourceName, int depth = 0)
    {
        if (depth > 32) throw new ArgumentException("过滤引用分析超过32层，请在完整预览中验证。", nameof(expression));
        var (operation, left, right) = SplitFilter(expression);
        if (operation is "||" or "&&" or "!")
        {
            foreach (string field in GetFilterFieldPaths(left, dataSourceName, depth + 1)) yield return field;
            if (right is not null)
                foreach (string field in GetFilterFieldPaths(right, dataSourceName, depth + 1)) yield return field;
        }
        else if (operation is not null)
        {
            if (!TryParseLiteral(left, out _)) yield return NormalizeField(left, dataSourceName);
            if (!TryParseLiteral(right!, out _)) yield return NormalizeField(right!, dataSourceName);
        }
        else if (!bool.TryParse(left, out _)) yield return NormalizeField(left, dataSourceName);
    }

    private static int FindTopLevel(string expression, string operation)
    {
        int depth = 0;
        bool inQuotes = false;
        for (int index = 0; index <= expression.Length - operation.Length; index++)
        {
            char current = expression[index];
            if (current == '"') inQuotes = !inQuotes;
            if (inQuotes) continue;
            if (current == '(') depth++;
            else if (current == ')') depth--;
            else if (depth == 0 && expression.AsSpan(index).StartsWith(operation, StringComparison.Ordinal)) return index;
        }

        return -1;
    }

    private static string TrimOuterParentheses(string expression)
    {
        while (expression.Length >= 2 && expression[0] == '(' && expression[^1] == ')' && FindMatchingClose(expression) == expression.Length - 1)
        {
            expression = expression[1..^1].Trim();
        }

        return expression;
    }

    private static int FindMatchingClose(string expression)
    {
        int depth = 0;
        bool inQuotes = false;
        for (int index = 0; index < expression.Length; index++)
        {
            if (expression[index] == '"') inQuotes = !inQuotes;
            if (inQuotes) continue;
            if (expression[index] == '(') depth++;
            else if (expression[index] == ')' && --depth == 0) return index;
        }

        return -1;
    }

    private static object? ParseOperand(ReportDataRow row, string text, ReportExecutionContext context, string? dataSourceName)
    {
        return TryParseLiteral(text, out object? literal) ? literal : ResolveField(row, NormalizeField(text, dataSourceName), context, dataSourceName);
    }

    /// <summary>运行及引用发现共用标量判定，裸条件与比较操作数的规则有意不同。</summary>
    private static bool TryParseLiteral(string text, out object? result)
    {
        string value = text.Trim();
        if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))) { result = value[1..^1]; return true; }
        if (string.Equals(value, "null", StringComparison.OrdinalIgnoreCase)) { result = null; return true; }
        if (bool.TryParse(value, out bool boolean)) { result = boolean; return true; }
        if (decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal number)) { result = number; return true; }
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)) { result = date; return true; }
        result = null; return false;
    }

    /// <summary>在不泄漏临时行上下文的前提下读取普通字段或关联父表字段。</summary>
    private static object? ResolveField(ReportDataRow row, string field, ReportExecutionContext context, string? dataSourceName)
    {
        ReportDataRow? previousRow = context.CurrentRow;
        string? previousDataSourceName = context.CurrentDataSourceName;
        try
        {
            context.CurrentRow = row;
            context.CurrentDataSourceName = dataSourceName;
            return context.GetCurrentFieldValue(field);
        }
        finally
        {
            context.CurrentRow = previousRow;
            context.CurrentDataSourceName = previousDataSourceName;
        }
    }

    /// <summary>将旧式 Fields 或当前源全名限定的字段还原为相对路径。只剥一层，保留关系和物理点号字段。</summary>
    /// <param name="expression">过滤操作数、排序、分组或显式关联键中的字段引用。</param>
    /// <param name="dataSourceName">实际求值的行源内部名称。未绑定时不猜测表名。</param>
    /// <returns>交给当前行读取的字段路径，其他前缀仍可能是关系名。</returns>
    internal static string NormalizeField(string expression, string? dataSourceName)
    {
        string field = expression.Trim().Trim('[', ']').Trim();
        if (field.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase)) return field[7..];
        return !string.IsNullOrWhiteSpace(dataSourceName) && field.Length > dataSourceName.Length &&
            field[dataSourceName.Length] == '.' && field.StartsWith(dataSourceName, StringComparison.OrdinalIgnoreCase)
            ? field[(dataSourceName.Length + 1)..] : field;
    }

}
