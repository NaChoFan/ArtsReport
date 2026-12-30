using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>
/// 提供基础报表表达式求值能力。
/// </summary>
public sealed partial class BasicReportExpressionEvaluator : IReportExpressionEvaluator
{
    /// <inheritdoc />
    public object? Evaluate(string expression, ExpressionEvaluationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string normalizedExpression = NormalizeExpression(StripOuterParentheses(expression.Trim()));
        // FRX 的外层表达式可以只含一个字段引用，如 [[Fields.Name]]。含运算符的多个片段仍由原有解析器处理。
        if (normalizedExpression.StartsWith('[') && normalizedExpression.EndsWith(']'))
        {
            string nested = NormalizeExpression(normalizedExpression);
            if (nested != normalizedExpression && (TryEvaluateField(nested, options, out var field)
                || TryEvaluateQualifiedField(nested, options.ExecutionContext, out field))) return field;
        }
        if (string.IsNullOrWhiteSpace(normalizedExpression)) return string.Empty;
        if (TryEvaluateTextLiteral(normalizedExpression, out object? literalValue)) return literalValue;
        if (options.ExecutionContext.DialogValues?.TryGetValue(normalizedExpression, out var input) == true) return input;
        if (TryEvaluateBoolean(normalizedExpression, options, out bool booleanValue)) return booleanValue;
        if (TryEvaluateSystemVariable(normalizedExpression, options, out object? systemValue)) return systemValue;
        if (TryEvaluateMatrixVariable(normalizedExpression, options, out object? matrixValue)) return matrixValue;
        if (TryEvaluateComparison(normalizedExpression, options, out bool comparisonValue)) return comparisonValue;
        if (TryJoinText(normalizedExpression, options, out object? joined)) return joined;
        int openIndex = normalizedExpression.IndexOf('(');
        if (openIndex > 0 && TryEvaluateFunction(normalizedExpression, openIndex, options, out object? functionValue)) return functionValue;
        if (TryEvaluateArithmetic(normalizedExpression, options, out object? arithmeticValue)) return arithmeticValue;
        if (TryEvaluateParameter(normalizedExpression, options, out object? parameterValue)) return parameterValue;
        if (TryEvaluateTotal(normalizedExpression, options, out object? totalValue)) return totalValue;
        if (TryEvaluateField(normalizedExpression, options, out object? fieldValue)) return fieldValue;
        if (TryEvaluateQualifiedField(normalizedExpression, options.ExecutionContext, out object? qualified)) return qualified;
        // 保留常量算式和带括号的字段名优先级，未识别的调用仍报告原函数名。
        if (openIndex > 0 && normalizedExpression.LastIndexOf(')') > openIndex)
            throw new ReportExpressionException($"暂不支持表达式函数 {normalizedExpression[..openIndex].Trim()}。");
        if (options.ExecutionContext.TryGetTotalValue(normalizedExpression, out object? bareTotalValue))
        {
            // 原生裸汇总名不继承加数的小数位数。用最大标度的十进制 1 精确约分，
            // 不经 double 或文本转换，也不改变字段、Totals. 显式引用和上下文中的累计值。
            const decimal unitAtMaximumScale = 1.0000000000000000000000000000m;
            return bareTotalValue is decimal amount ? amount / unitAtMaximumScale : bareTotalValue;
        }
        return normalizedExpression;
    }

    /// <summary>解析报表日期、页码与双遍状态。Date 使用本次执行时间，Page 是逻辑页码，Page# 是绝对页码。</summary>
    private static bool TryEvaluateSystemVariable(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = expression.ToLowerInvariant() switch
        {
            "date" => options.ExecutionContext.ReportDate,
            "row#" => options.ExecutionContext.RowNumbers.Group,
            "absrow#" => options.ExecutionContext.RowNumbers.Absolute,
            "page" => options.ExecutionContext.CurrentPageNumber,
            "pagen" => options.FormatPageNumber?.Invoke(options.ExecutionContext.CurrentPageNumber, null)
                ?? $"Page {options.ExecutionContext.CurrentPageNumber}",
            "page#" => options.ExecutionContext.AbsolutePageNumber,
            "totalpages" => options.ExecutionContext.TotalPages,
            "totalpages#" => options.ExecutionContext.TotalPages,
            "pagenofm" => options.FormatPageNumber?.Invoke(options.ExecutionContext.CurrentPageNumber, options.ExecutionContext.TotalPages)
                ?? $"Page {options.ExecutionContext.CurrentPageNumber} of {options.ExecutionContext.TotalPages}",
            "firstpass" or "engine.firstpass" => options.ExecutionContext.IsFirstPass,
            "finalpass" or "engine.finalpass" => options.ExecutionContext.IsFinalPass,
            _ => null,
        };
        return value is not null;
    }

    /// <summary>解析 [Totals.汇总名] 声明式运行汇总值。</summary>
    private static bool TryEvaluateTotal(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        if (!expression.StartsWith("Totals.", StringComparison.OrdinalIgnoreCase)) return false;
        value = options.ExecutionContext.GetTotalValue(expression["Totals.".Length..]);
        return true;
    }

    private static string NormalizeExpression(string expression)
    {
        string value = expression.Trim();
        var expressions = ReportTextExpressionParser.Find(value);
        bool isSingleBracketExpression = expressions.Count == 1 && expressions[0].Index == 0 && expressions[0].Length == value.Length;
        return isSingleBracketExpression ? value[1..^1].Trim() : value;
    }

    /// <summary>计算包含字段、参数及矩阵帧引用的基础四则运算表达式，代码区替换与常量计算各只有一个入口。</summary>
    private static bool TryEvaluateArithmetic(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        if (!expression.Any(character => character is '+' or '-' or '*' or '/' or '%')) return false;
        // 已登记的 Sub-Total 一类完整名称具有标识符语义，不能把连接符当作减号。
        if (!expression.Contains('[') && expression.Contains('-') && options.ExecutionContext.TryGetTotalValue(expression, out _))
            return false;

        // 单个限定字段可能含连接符。仅已知源名中的标点或行中真实存在的完整列名可以优先于算术运算。
        if (TryEvaluateQualifiedField(expression, options.ExecutionContext, out value, requireSingleField: true)) return true;
        string computable = ReplaceArithmeticReferences(expression, options);
        try
        {
            value = ComputeConstantExpression(computable);
            // 只对显式选择严格模式的实际运算检查；默认保留既有返回值，比较递归沿同一options传播。
            if (options.RequireFiniteBasicArithmetic && (value is double number && !double.IsFinite(number)
                || value is float single && !float.IsFinite(single)))
                throw new ReportExpressionException("基础算术结果不是有限数值，请检查除零或溢出。");
            return true;
        }
        catch (Exception exception) when (exception is EvaluateException or SyntaxErrorException or FormatException)
        {
            throw new ReportExpressionException($"无法计算表达式“{expression}”：{exception.Message}");
        }
    }

    /// <summary>
    /// 只在空表中计算常量表达式：字段已转义为数值/字符串/日期字面量，不注册列、行或用户对象，
    /// 因此不会访问业务类型的动态成员；未知列仍由System.Data明确拒绝。
    /// 此局部说明不适用于绑定自定义DataColumn类型的通用DataTable，不能扩大到整个程序集。
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only constant expressions are evaluated in a new empty table. No columns, rows, or user objects are supplied; there are no user-type members to preserve.")]
    private static object ComputeConstantExpression(string expression)
    {
        using DataTable table = new();
        return table.Compute(expression, string.Empty);
    }

    /// <summary>把运行时字段值转换为 DataTable.Compute 可识别的安全字面量。</summary>
    private static string ToComputeLiteral(object? value)
    {
        if (value is null or DBNull) return "NULL";
        if (value is bool boolean) return boolean ? "TRUE" : "FALSE";
        if (value is DateTime date) return $"#{date:yyyy-MM-dd HH:mm:ss}#";
        if (value is string text) return $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "NULL";
    }
    private static bool TryEvaluateParameter(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        if (!expression.StartsWith("Parameters.", StringComparison.OrdinalIgnoreCase)) return false;
        value = options.ExecutionContext.Parameters.Get(expression["Parameters.".Length..]);
        return true;
    }

    /// <summary>匹配显式字段引用中最长的已注册表名，兼容表名内含点号。保留参数、汇总和旧式 Fields 命名空间。</summary>
    /// <param name="expression">已去除外围方括号的字段路径。</param>
    /// <param name="context">当前执行中已载入的表，不根据列名猜测所属表。</param>
    /// <returns>匹配的运行表，未声明或非字段引用返回空。</returns>
    private static ReportDataTable? FindQualifiedTable(string expression, ReportExecutionContext context)
    {
        int dot = expression.IndexOf('.');
        if (dot <= 0) return null;
        if (expression.IndexOf('.', dot + 1) >= 0)
            return ReportFieldReference.FindSource(expression, context.Tables, static table => table.Name);
        string name = expression[..dot];
        return ReportFieldReference.CanQualifySource(name) && context.TryGetTable(name, out var table) ? table : null;
    }

    /// <summary>读取显式表名限定的字段。尾带优先使用已排入本页的末行，当前源共享 Fields 的关系导航，独立表未遍历时取首行。</summary>
    /// <param name="expression">不含最外层分隔符的表达式。</param>
    /// <param name="context">提供当前行、运行表及页脚末行的本次执行上下文。</param>
    /// <param name="value">读取结果，字段不存在或当前行为空时可为空。</param>
    /// <param name="requireSingleField">算术分派前检查时，含运算符的列名必须在行中完整存在。</param>
    /// <returns>已识别为运行表的字段引用时返回真。</returns>
    internal static bool TryEvaluateQualifiedField(string expression, ReportExecutionContext context, out object? value, bool requireSingleField = false)
    {
        value = null;
        var table = FindQualifiedTable(expression, context);
        if (table is null) return false;
        string path = expression[(table.Name.Length + 1)..];
        // 换页可能由下一条记录触发，此时 CurrentRow 仍指向新页，不能让旧页的金额提前跳到下一行。
        bool current = context.FooterRows is null && string.Equals(context.CurrentDataSourceName, table.Name, StringComparison.OrdinalIgnoreCase);
        var row = current ? context.CurrentRow : context.FooterRows?.GetValueOrDefault(table.Name) ?? table.Rows.FirstOrDefault();
        if (requireSingleField && path.Any(character => character is '+' or '-' or '*' or '/' or '%'))
            return row is not null && row.TryGet(path, out value);
        if (current) value = context.GetCurrentFieldValue(path);
        else row?.TryGet(path, out value);
        return true;
    }

    private static bool TryEvaluateField(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        if (!expression.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase)) return false;
        value = options.ExecutionContext.GetCurrentFieldValue(expression["Fields.".Length..]);
        return true;
    }

    /// <summary>仅分派占据整个表达式的函数调用，负号和四则运算留给对应的参数递归求值。</summary>
    /// <param name="expression">已去除外层报表括号的表达式。</param>
    /// <param name="openIndex">首个左圆括号的位置，其前应为函数名。</param>
    /// <param name="options">当前行、汇总及算术选项。</param>
    /// <param name="value">完整调用的求值结果。</param>
    /// <returns>普通字段、顶层算式等交给后续入口处理。</returns>
    /// <exception cref="ReportExpressionException">函数参数或调用边界无效。</exception>
    private static bool TryEvaluateFunction(string expression, int openIndex, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        string name = expression[..openIndex].Trim().ToLowerInvariant();
        int closeIndex = FindExpressionBoundary(expression, string.Empty, true, openIndex);
        if (closeIndex != expression.Length - 1)
        {
            if (name == "formatnumber") throw new ReportExpressionException("FormatNumber 需要完整的函数调用。");
            return false;
        }

        string argumentText = expression[(openIndex + 1)..closeIndex].Trim();
        if (name.EndsWith(".substring", StringComparison.Ordinal))
        {
            value = ReadSubstring(expression[..openIndex].Trim()[..^".Substring".Length], argumentText, options);
            return true;
        }
        switch (name)
        {
            case "engine.getbookmarkpage":
                var bookmark = Convert.ToString(EvaluateArgument(argumentText, options), CultureInfo.InvariantCulture);
                value = bookmark is null ? 0 : options.ExecutionContext.BookmarkPages?.GetValueOrDefault(bookmark) ?? 0;
                break;
            case "formatnumber":
                value = EvaluateFormatNumber(argumentText, options);
                break;
            case "upper":
            case "lower":
            case "len":
                string? text = Convert.ToString(EvaluateArgument(argumentText, options), CultureInfo.InvariantCulture);
                value = name == "len" ? text?.Length ?? 0 : name == "upper" ? text?.ToUpperInvariant() : text?.ToLowerInvariant();
                break;
            case "isnull":
                // 双参 IsNull 由 System.Data 处理，单参判断同时识别算术空值 DBNull。
                if (FindTopLevelOperator(argumentText, ",") >= 0) return false;
                value = EvaluateArgument(argumentText, options) is null or DBNull;
                break;
            default:
                return TryEvaluateAggregate(name, argumentText, options, out value);
        }
        return true;
    }

    /// <summary>按原始类型求值，数值字面量和字段使用同一操作数入口，精度不做截断或舍入。</summary>
    /// <param name="argumentText">值表达式和可选的整数小数位表达式。</param>
    /// <param name="options">递归沿用当前行、汇总范围及严格算术设置。</param>
    /// <returns>按当前区域格式化的文本。</returns>
    /// <exception cref="ReportExpressionException">参数缺失、精度非法或严格模式出现非有限值。</exception>
    private static string EvaluateFormatNumber(string argumentText, ExpressionEvaluationOptions options)
    {
        List<string> arguments = SplitArguments(argumentText).ConvertAll(StripOuterParentheses);
        if (arguments.Count is not (1 or 2) || arguments.Any(string.IsNullOrWhiteSpace))
            throw new ReportExpressionException("FormatNumber 需要一个值和可选的小数位数。");

        // C# 无后缀实数字面量是 double，货币字段和 m 后缀常量保留 decimal，避免中点舍入差异。
        string input = arguments[0];
        object? value;
        if (input[^1] is 'm' or 'M' && decimal.TryParse(input.AsSpan(0, input.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal amount))
            value = amount;
        else if (input.AsSpan().IndexOfAny('.', 'e', 'E') >= 0 && double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out double real))
            value = real;
        else value = EvaluateOperand(input, options);
        if (options.RequireFiniteBasicArithmetic && (value is double number && !double.IsFinite(number)
            || value is float single && !float.IsFinite(single)))
            throw new ReportExpressionException("FormatNumber 的数值必须为有限数值。");

        int? digits = null;
        if (arguments.Count == 2)
        {
            if (int.TryParse(arguments[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int literal)) digits = literal;
            else if (EvaluateArgument(arguments[1], options) is int computed) digits = computed;
            else throw new ReportExpressionException("FormatNumber 的小数位数必须为整数。");
        }
        return ReportNumberFunction.Format(value, digits);
    }

    private static bool TryEvaluateAggregate(string name, string argumentText, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        if (name is not ("sum" or "count" or "avg" or "min" or "max")) return false;

        IReadOnlyList<ReportDataRow> rows = options.ExecutionContext.CurrentGroupRows ?? [];
        List<string> arguments = SplitArguments(argumentText);
        if (name == "count" && arguments.Count == 0)
        {
            value = rows.Count;
            return true;
        }

        string valueExpression = arguments.Count > 0 ? arguments[0] : string.Empty;
        string? conditionExpression = arguments.Count > 1 ? arguments[1] : null;
        List<object?> values = EvaluateRows(rows, valueExpression, conditionExpression, options);
        if (name == "count")
        {
            value = values.Count(item => item is not null);
            return true;
        }

        if (name is "sum" or "avg")
        {
            List<decimal> numbers = values.Where(item => item is not null).Select(ToDecimal).ToList();
            value = name == "sum" ? numbers.Sum() : numbers.Count == 0 ? 0m : numbers.Average();
            return true;
        }

        List<object> nonNullValues = values.Where(item => item is not null).Cast<object>().ToList();
        value = nonNullValues.Count == 0
            ? null
            : name == "min"
                ? nonNullValues.Min(ReportAggregateComparer.Instance)
                : nonNullValues.Max(ReportAggregateComparer.Instance);
        return true;
    }

    /// <summary>按当前组、页或报表的实际输出行汇总。限定字段选择自己的行，不能给每项重复计算独立表首行或页脚末行。</summary>
    /// <param name="rows">按布局顺序交付的汇总范围，可能包含多张表的记录。</param>
    /// <param name="expression">聚合值表达式，以显式字段开头时由该字段确定行源。</param>
    /// <param name="conditionExpression">可选的逐行过滤条件。</param>
    /// <param name="options">当前执行上下文，完成或失败后恢复原行、行源和页脚状态。</param>
    /// <returns>属于本次范围且满足条件的值，重复打印的记录按实际出现次数计入。</returns>
    private static List<object?> EvaluateRows(IReadOnlyList<ReportDataRow> rows, string expression, string? conditionExpression, ExpressionEvaluationOptions options)
    {
        var context = options.ExecutionContext;
        var previousRow = context.CurrentRow;
        var previousSource = context.CurrentDataSourceName;
        var previousFooter = context.FooterRows;
        string reference = expression.Trim();
        int end = reference.IndexOf(']');
        if (reference.StartsWith('[') && end > 0) reference = reference[1..end].Trim();
        var table = FindQualifiedTable(reference, context);
        // 分组及数据尾带已限定单一行源。仅在页、报表等混合行范围按对象身份区分表，避免同名列互相串值。
        HashSet<ReportDataRow>? members = table is not null && context.Tables.Count > 1 &&
            (previousFooter is not null || !string.Equals(previousSource, table.Name, StringComparison.OrdinalIgnoreCase))
            ? table.Rows.ToHashSet() : null;
        try
        {
            if (table is not null)
            {
                context.CurrentDataSourceName = table.Name;
                context.FooterRows = null;
            }
            List<object?> values = [];
            foreach (ReportDataRow row in rows)
            {
                if (members is not null && !members.Contains(row)) continue;
                context.CurrentRow = row;
                if (!string.IsNullOrWhiteSpace(conditionExpression) &&
                    new BasicReportExpressionEvaluator().Evaluate(conditionExpression, options) is not true)
                {
                    continue;
                }

                values.Add(new BasicReportExpressionEvaluator().Evaluate(expression, options));
            }

            return values;
        }
        finally
        {
            context.CurrentRow = previousRow;
            context.CurrentDataSourceName = previousSource;
            context.FooterRows = previousFooter;
        }
    }

    private static bool TryEvaluateComparison(string expression, ExpressionEvaluationOptions options, out bool value)
    {
        foreach (string operation in new[] { ">=", "<=", "!=", "==", ">", "<" })
        {
            int index = FindTopLevelOperator(expression, operation);
            if (index <= 0) continue;
            object? left = EvaluateOperand(expression[..index], options);
            object? right = EvaluateOperand(expression[(index + operation.Length)..], options);
            int comparison = ReportAggregateComparer.Instance.Compare(left, right);
            value = operation switch
            {
                "==" => comparison == 0,
                "!=" => comparison != 0,
                ">" => comparison > 0,
                ">=" => comparison >= 0,
                "<" => comparison < 0,
                "<=" => comparison <= 0,
                _ => false,
            };
            return true;
        }

        value = false;
        return false;
    }

    private static int FindTopLevelOperator(string expression, string operation)
    {
        return FindExpressionBoundary(expression, operation, false);
    }
    private static object? EvaluateOperand(string text, ExpressionEvaluationOptions options)
    {
        string value = text.Trim();
        if (TryEvaluateTextLiteral(value, out object? literal)) return literal;
        if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\''))) return value[1..^1];
        if (string.Equals(value, "null", StringComparison.OrdinalIgnoreCase)) return null;
        if (bool.TryParse(value, out bool boolean)) return boolean;
        if (decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal number)) return number;
        object? result = new BasicReportExpressionEvaluator().Evaluate(value, options);
        // 保留直接算术返回DBNull的兼容类型，但参与比较时按空值语义处理，不能误判为非空对象。
        return result is DBNull ? null : result;
    }

    /// <summary>仅按顶层逗号拆分参数，嵌套调用、方括号字段及转义字符串中的逗号保留原义。</summary>
    /// <param name="text">不含函数外层圆括号的参数文本。</param>
    /// <returns>按原顺序返回参数，保留缺项供函数校验。</returns>
    private static List<string> SplitArguments(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        List<string> arguments = [];
        int start = 0;
        int index;
        while ((index = FindExpressionBoundary(text, ",", false, start)) >= 0)
        {
            arguments.Add(text[start..index].Trim());
            start = index + 1;
        }

        arguments.Add(text[start..].Trim());
        return arguments;
    }

    private static decimal ToDecimal(object? value)
    {
        if (decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal number))
        {
            return number;
        }

        throw new ReportExpressionException($"汇总值“{value}”不是有效数字。");
    }

    private static object? EvaluateArgument(string argumentText, ExpressionEvaluationOptions options)
    {
        return new BasicReportExpressionEvaluator().Evaluate(argumentText, options);
    }

    private sealed class ReportAggregateComparer : IComparer<object>
    {
        public static ReportAggregateComparer Instance { get; } = new();

        public int Compare(object? x, object? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            if (decimal.TryParse(Convert.ToString(x, CultureInfo.InvariantCulture), out decimal left) &&
                decimal.TryParse(Convert.ToString(y, CultureInfo.InvariantCulture), out decimal right))
            {
                return left.CompareTo(right);
            }

            return StringComparer.CurrentCultureIgnoreCase.Compare(Convert.ToString(x), Convert.ToString(y));
        }
    }
}
