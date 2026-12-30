using System.Globalization;
using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 负责在布局前对数据带行执行组合过滤和多字段稳定排序。
/// </summary>
internal static class BandRowProcessor
{
    private static readonly string[] ComparisonOperators = [">=", "<=", "!=", "==", ">", "<"];

    /// <summary>按报表带配置返回处理后的行，不修改原始数据表。</summary>
    /// <param name="band">指定筛选、排序、层级和行数的当前数据带。</param>
    /// <param name="rows">当前带的所有候选记录。</param>
    /// <param name="context">本次打印或预览的参数和关联数据。</param>
    /// <param name="indents">仅层级列表生成每行在栏内的偏移。</param>
    /// <param name="groups">本数据带对应的分组头，按由外至内的顺序排列。</param>
    /// <param name="evaluate">复用分组切换使用的受限分组表达式求值器。</param>
    /// <param name="rankByCount">首排序键是否已通过双遍组计数声明核验。</param>
    /// <returns>经过筛选、排序和层级遍历，再按最大记录数截取的可见数据行。</returns>
    public static List<ReportDataRow> Process(ReportBand band, IEnumerable<ReportDataRow> rows, ReportExecutionContext context,
        out Dictionary<ReportDataRow, double>? indents, IReadOnlyList<ReportBand>? groups = null,
        Func<string, ReportExecutionContext, object?>? evaluate = null, bool rankByCount = false)
    {
        if (context.DialogFilter is { } filter) rows = rows.Where(row => filter(band, row));
        IEnumerable<ReportDataRow> result = string.IsNullOrWhiteSpace(band.FilterExpression)
            ? rows
            : rows.Where(row => Matches(row, band.FilterExpression, context, band.DataSourceName));
        List<ReportSortDefinition> sorts = GetEffectiveSorts(band);
        var comparer = context.BandTextComparison is { } compare
            ? new ReportValueComparer(textComparison: compare) : ReportValueComparer.Instance;
        IOrderedEnumerable<ReportDataRow>? ordered = null;
        if (rankByCount && groups is [var group] && evaluate is not null)
        {
            // 只统计实际参与分组的行。计数相等时继续使用原有的次级排序键。
            var ranked = result.Select(row => (Row: row, Key: BandLayoutPlanner.GetGroupValue(
                row, group.GroupExpression, context, band.DataSourceName, evaluate)?.ToString() ?? "")).ToList();
            var counts = ranked.ToLookup(item => item.Key, StringComparer.Ordinal);
            var ranks = new Dictionary<ReportDataRow, int>();
            foreach (var item in ranked) ranks[item.Row] = counts[item.Key].Count();
            result = ranked.Select(item => item.Row);
            AppendOrder(sorts[0].Direction, row => ranks[row]);
            sorts.RemoveAt(0);
        }
        if (groups is not null)
        {
            // 组键先于数据带的排序键。未开启组排序的旧模板继续按输入或数据带已有顺序切组。
            foreach (var header in groups)
            {
                if (header.GroupSortOrder == ReportSortDirection.None || string.IsNullOrWhiteSpace(header.GroupExpression)) continue;
                AppendOrder(header.GroupSortOrder, row =>
                    BandLayoutPlanner.GetGroupValue(row, header.GroupExpression, context, band.DataSourceName, evaluate));
            }
        }
        foreach (ReportSortDefinition sort in sorts)
        {
            string field = NormalizeField(sort.Expression, band.DataSourceName);
            AppendOrder(sort.Direction, row => ResolveField(row, field, context, band.DataSourceName));
        }

        void AppendOrder(ReportSortDirection direction, Func<ReportDataRow, object?> keySelector)
        {
            ordered = ordered is null
                ? direction == ReportSortDirection.Descending
                    ? result.OrderByDescending(keySelector, comparer)
                    : result.OrderBy(keySelector, comparer)
                : direction == ReportSortDirection.Descending
                    ? ordered.ThenByDescending(keySelector, comparer)
                    : ordered.ThenBy(keySelector, comparer);
        }

        IEnumerable<ReportDataRow> processed = ordered ?? result;
        if (!string.IsNullOrWhiteSpace(band.IdColumn) || !string.IsNullOrWhiteSpace(band.ParentIdColumn))
            return BandHierarchy.Order(band, processed, out indents);
        indents = null;
        return (band.MaxRows > 0 ? processed.Take(band.MaxRows) : processed).ToList();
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
            if (right is DateTime && left is string leftText && DateTime.TryParse(leftText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var leftDate))
                left = leftDate;
            if (left is DateTime && right is string rightText && DateTime.TryParse(rightText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var rightDate))
                right = rightDate;
            int comparison = ReportValueComparer.Instance.Compare(left, right);
            return operation switch
            {
                "==" => comparison == 0, "!=" => comparison != 0,
                ">" => comparison > 0, ">=" => comparison >= 0,
                "<" => comparison < 0, "<=" => comparison <= 0, _ => false,
            };
        }
        if (bool.TryParse(value, out bool boolean)) return boolean;
        object? fieldValue = TryReadParameter(value, context, out var parameter) ? parameter :
            ResolveField(row, NormalizeField(value, dataSourceName), context, dataSourceName);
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
            foreach (var operand in new[] { left, right! })
            {
                foreach (var part in StringParts(operand) ?? [operand])
                    if (!TryParseLiteral(part, out _)) yield return NormalizeField(part, dataSourceName);
            }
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
        if (StringParts(text) is { } parts)
            return string.Concat(parts.Select(part => Convert.ToString(ParseScalar(row, part, context, dataSourceName), CultureInfo.CurrentCulture)));
        return ParseScalar(row, text, context, dataSourceName);
    }

    /// <summary>识别由字段、参数和双引号常量组成的完整字符串连接。首对操作数必须含字符串，避免把数字相加误当成拼接。</summary>
    /// <param name="text">比较运算符一侧的完整表达式。</param>
    /// <returns>仅含受限标量的列表。普通单值及未知语法继续走原有解析分支。</returns>
    private static string[]? StringParts(string text)
    {
        if (!text.Contains('+') || !text.Contains('"')) return null;
        const string atom = """(?:\[[^\[\]\r\n]+\]|"[^"\\\r\n]*")""";
        const string pattern = @"\A\s*" + atom + @"(?:\s*\+\s*" + atom + @")+\s*\z";
        const RegexOptions flags = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
        if (!Regex.IsMatch(text, pattern, flags)) return null;
        var parts = Regex.Matches(text, atom, flags).Select(match => match.Value).ToArray();
        return parts[0][0] == '"' || parts[1][0] == '"' ? parts : null;
    }

    /// <summary>按已有优先级读取参数、界面输入、常量或本行关联字段。不会将来自参数的字符串再次作为表达式解析。</summary>
    private static object? ParseScalar(ReportDataRow row, string text, ReportExecutionContext context, string? dataSourceName)
    {
        if (TryReadParameter(text, context, out var parameter)) return parameter;
        if (context.DialogValues?.TryGetValue(text.Trim().Trim('[', ']'), out var input) == true) return input;
        return TryParseLiteral(text, out object? literal) ? literal : ResolveField(row, NormalizeField(text, dataSourceName), context, dataSourceName);
    }

    /// <summary>显式参数从本次参数包读取，不能命中同名业务列。物理列可使用 Fields 前缀。</summary>
    private static bool TryReadParameter(string text, ReportExecutionContext context, out object? value)
    {
        value = null;
        var path = text.Trim();
        if (!path.StartsWith("[Parameters.", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(']')) return false;
        var key = path["[Parameters.".Length..^1];
        if (!context.Parameters.TryGet(key, out value))
            throw new ReportLayoutException($"筛选参数 {key} 未提供。");
        return true;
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
