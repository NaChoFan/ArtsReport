namespace ArtsReport.Scripting;

public sealed partial class BasicReportExpressionEvaluator
{
    /// <summary>按C#优先级求布尔组合，短路时不执行右侧回调；字段、函数和比较仍委托统一Evaluate入口。</summary>
    private bool TryEvaluateBoolean(string expression, ExpressionEvaluationOptions options, out bool value)
    {
        if (bool.TryParse(expression, out value)) return true;
        int index = FindTopLevelOperator(expression, "||");
        if (index >= 0)
        {
            value = EvaluateBooleanOperand(expression[..index], options) || EvaluateBooleanOperand(expression[(index + 2)..], options);
            return true;
        }
        index = FindTopLevelOperator(expression, "&&");
        if (index >= 0)
        {
            value = EvaluateBooleanOperand(expression[..index], options) && EvaluateBooleanOperand(expression[(index + 2)..], options);
            return true;
        }
        if (expression.StartsWith('!') && !expression.StartsWith("!=", StringComparison.Ordinal))
        {
            value = !EvaluateBooleanOperand(expression[1..], options);
            return true;
        }
        return false;
    }

    /// <summary>不把字符串或数字当作真值，以免未知表达式使筛选悄悄包含全部记录。</summary>
    private bool EvaluateBooleanOperand(string expression, ExpressionEvaluationOptions options) => Evaluate(expression, options) is bool value
        ? value : throw new ReportExpressionException("布尔表达式的操作数必须返回布尔值。");

    /// <summary>只移除包住整条表达式的括号；不删除(a)+(b)中属于不同操作数的括号。</summary>
    private static string StripOuterParentheses(string expression)
    {
        while (expression.StartsWith('(') && expression.EndsWith(')') && FindExpressionBoundary(expression, string.Empty, true) == expression.Length - 1)
            expression = expression[1..^1].Trim();
        return expression;
    }

    /// <summary>定位顶层运算符或最外括号终点，跳过字段方括号、单双引号及转义字符中的标点。</summary>
    private static int FindExpressionBoundary(string expression, string operation, bool outerClose, int start = 0)
    {
        int depth = 0, brackets = 0;
        char quote = '\0';
        for (int index = start; index < expression.Length; index++)
        {
            char current = expression[index];
            if (quote != '\0')
            {
                if (current == '\\') { index++; continue; }
                if (current == quote) quote = '\0';
                continue;
            }
            if (current is '"' or '\'') { quote = current; continue; }
            if (current == '[') { brackets++; continue; }
            if (current == ']') { brackets--; continue; }
            if (brackets > 0) continue;
            if (current == '(') { depth++; continue; }
            if (current == ')')
            {
                depth--;
                if (outerClose && depth == 0) return index;
                continue;
            }
            if (!outerClose && depth == 0 && expression.AsSpan(index).StartsWith(operation, StringComparison.Ordinal)) return index;
        }
        return -1;
    }
}
