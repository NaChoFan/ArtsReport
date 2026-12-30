using System.Globalization;
using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Scripting;

public sealed partial class BasicReportExpressionEvaluator
{
    /// <summary>仅支持字段、文本常量和加号组成的字符串拼接。引号与方括号中的加号属于数据，不参与切分。</summary>
    /// <param name="expression">已去掉最外层报表分隔符的表达式。</param>
    /// <param name="options">当前数据行及关系导航设定。</param>
    /// <param name="value">按 C# 字符串拼接规则合成的结果，空字段贡献空串。</param>
    /// <returns>至少包含一个双引号文本常量且所有操作数均已识别时返回真。</returns>
    private static bool TryJoinText(string expression, ExpressionEvaluationOptions options, out object? value)
    {
        value = null;
        if (!expression.Contains('"') || !expression.Contains('+')) return false;
        var result = new System.Text.StringBuilder();
        bool hasLiteral = false;
        int start = 0;
        while (start < expression.Length)
        {
            int end = FindExpressionBoundary(expression, "+", false, start);
            string item = expression[start..(end < 0 ? expression.Length : end)].Trim();
            if (TryEvaluateTextLiteral(item, out var part))
                hasLiteral = true;
            else
            {
                string key = NormalizeExpression(item);
                if (key == item || key.Contains('[') || key.Contains(']') ||
                    !(TryEvaluateField(key, options, out part) || TryEvaluateParameter(key, options, out part)
                      || TryEvaluateQualifiedField(key, options.ExecutionContext, out part))) return false;
            }
            result.Append(part);
            if (end < 0)
            {
                if (hasLiteral) value = result.ToString();
                return hasLiteral;
            }
            start = end + 1;
        }
        return false;
    }

    /// <summary>将数值字段或单层算式的显式十进制转换交给现有常量计算器。只在模板代码区、替换字段值之前调用。</summary>
    /// <param name="code">无字符串常量的算术代码片段。</param>
    /// <returns>目标类型固定为 Decimal 的算式，无法识别的转换仍按原有路径报错。</returns>
    private static string RewriteDecimalCasts(string code) => !code.Contains("(decimal)", StringComparison.Ordinal) ? code :
        Regex.Replace(code, @"\(decimal\)\s*(\[[^\[\]]+\]|\([^()]+\))",
            "Convert($1,'System.Decimal')", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>按零基索引截取单个字段的文本，例如用商品首字母分组。不允许访问任意 CLR 成员或调用其他实例方法。</summary>
    /// <param name="target">原始带方括号的字段引用。</param>
    /// <param name="arguments">非负起点及可选长度，均为整数字面量。</param>
    /// <param name="options">当前字段及关系作用域。</param>
    /// <returns>指定范围内的文本，无记录的版式预览保持空白。</returns>
    /// <exception cref="ReportExpressionException">引用无法解析、参数不合法或范围超过字段长度。</exception>
    private static string ReadSubstring(string target, string arguments, ExpressionEvaluationOptions options)
    {
        string path = NormalizeExpression(target);
        var parts = SplitArguments(arguments);
        if (path == target || path.Contains('[') || path.Contains(']') ||
            !(TryEvaluateField(path, options, out var field) || TryEvaluateQualifiedField(path, options.ExecutionContext, out field)) ||
            parts.Count is < 1 or > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int start))
            throw new ReportExpressionException("Substring 需要字段引用、非负起点和可选长度。");
        string text = Convert.ToString(field, CultureInfo.InvariantCulture) ?? string.Empty;
        int length = text.Length - start;
        if (parts.Count == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out length))
            throw new ReportExpressionException("Substring 的长度必须是非负整数。");
        if (field is null or DBNull) return string.Empty;
        if (start > text.Length || length > text.Length - start)
            throw new ReportExpressionException("Substring 截取范围超过字段长度。");
        return text.Substring(start, length);
    }
}
