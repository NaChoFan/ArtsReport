using System.Text.RegularExpressions;

namespace ArtsReport.Scripting;

public sealed partial class BasicReportExpressionEvaluator
{
    /// <summary>仅解析当前Matrix名称下的位置及产品聚合变量，不能访问别的交叉表或反射任意属性。</summary>
    private static bool TryEvaluateMatrixVariable(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        var frame = options.ExecutionContext.CurrentMatrixCell;
        if (frame is null) return false;
        if (expression.EndsWith(']') && expression.Contains("Values[", StringComparison.OrdinalIgnoreCase))
        {
            var reference = Regex.Match(expression, @"\A(?<cast>\(int\)\s*)?(?<name>[a-z_]\w*)\.(?<axis>Row|Column)Values\[(?<index>[0-9]+)\]\z",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
            if (reference.Success)
            {
                if (!reference.Groups["name"].Value.Equals(frame.Name, StringComparison.OrdinalIgnoreCase))
                    throw new ReportExpressionException("维度条件只能读取当前交叉表。");
                var values = reference.Groups["axis"].Value.Equals("Row", StringComparison.OrdinalIgnoreCase) ? frame.RowValues : frame.ColumnValues;
                if (!int.TryParse(reference.Groups["index"].Value, out int index) || index >= values.Count)
                    throw new ReportExpressionException("维度条件索引超出当前交叉格的分组层数。");
                value = values[index];
                if (!reference.Groups["cast"].Success) return true;
                if (!int.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out int integer))
                    throw new ReportExpressionException("当前维度值不能转换为整数。");
                value = integer;
                return true;
            }
        }
        // Value只在矩阵正文聚合帧内是聚合值别名，不能落到未知表达式的文字回退或借宿主行字段。
        if (expression.Equals("Value", StringComparison.OrdinalIgnoreCase)) { value = frame.AggregateValue; return true; }
        string prefix = frame.Name + ".";
        if (!expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            if (Regex.IsMatch(expression, @"^[A-Za-z_][A-Za-z0-9_]*\.(RowIndex|ColumnIndex|AggregateValue)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new ReportExpressionException("Matrix位置表达式必须引用当前交叉表名称。");
            return false;
        }
        string member = expression[prefix.Length..];
        value = member.ToLowerInvariant() switch { "rowindex" => frame.RowIndex, "columnindex" => frame.ColumnIndex, "aggregatevalue" => frame.AggregateValue, _ => null };
        bool known = member.Equals("RowIndex", StringComparison.OrdinalIgnoreCase) || member.Equals("ColumnIndex", StringComparison.OrdinalIgnoreCase) || member.Equals("AggregateValue", StringComparison.OrdinalIgnoreCase);
        if (!known && Regex.IsMatch(member, @"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)) throw new ReportExpressionException("当前Matrix不支持此位置属性。");
        return known;
    }

    /// <summary>替换数学表达式中的当前位置，跳过字符串字面量；剩余表达式仍由原算术入口处理。</summary>
    private static string ReplaceMatrixVariables(string expression, ExpressionEvaluationOptions options)
    {
        return Regex.Replace(expression, "\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*'|\\b[A-Za-z_][A-Za-z0-9_]*\\.(?:RowIndex|ColumnIndex|AggregateValue)\\b|\\bValue\\b",
            match =>
            {
                if (match.Value.StartsWith('"') || match.Value.StartsWith('\'')) return match.Value;
                // Parameters.Value、Fields.Value及其他对象成员不能被短名替换吃掉；字符串保持原规则。
                if (match.Value.Equals("Value", StringComparison.OrdinalIgnoreCase)
                    && (match.Index > 0 && expression[match.Index - 1] == '.' || match.Index + match.Length < expression.Length && expression[match.Index + match.Length] == '.')) return match.Value;
                return TryEvaluateMatrixVariable(match.Value, options, out object? value) ? ToComputeLiteral(value) : match.Value;
            }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
