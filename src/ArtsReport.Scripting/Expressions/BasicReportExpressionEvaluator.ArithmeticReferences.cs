using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Scripting;

public sealed partial class BasicReportExpressionEvaluator
{
    /// <summary>只在原表达式代码区替换算术引用；新插入的安全字面量不再次当成字段或脚本解释。</summary>
    private static string ReplaceArithmeticReferences(string expression, ExpressionEvaluationOptions options)
        => ReportTextExpressionParser.RewriteCode(expression, code =>
        {
            code = RewriteDecimalCasts(code);
            // 与设计期字段/参数引用使用相同的Unicode字母/数字类别，中文候选不再只在单独读取时有效。
            string replaced = Regex.Replace(code, @"\[(?:(?<row>Row#|AbsRow#)|(?:(?<kind>Fields|Parameters)\.)?(?<path>[\p{L}_][\p{L}\p{N}_.]*)|(?<qualified>[\p{L}\p{N}_. -]+\.[\p{L}_][\p{L}\p{N}_.]*)|(?<total>[\p{L}_][\p{L}\p{N}_ -]*))\]", match =>
            {
                if (match.Groups["row"].Success && TryEvaluateSystemVariable(match.Groups["row"].Value, options, out var row))
                    return ToComputeLiteral(row);
                // 算式内带连接符的汇总名只允许精确命中已经登记的总计，不把未知名称拆成两项减法。
                if (match.Groups["total"].Success)
                    return options.ExecutionContext.TryGetTotalValue(match.Groups["total"].Value, out var total)
                        ? ToComputeLiteral(total) : match.Value;
                // 带连接符或空格的源名只在精确命中运行表时可用，不能放宽普通裸字段和参数的算术语法。
                if (match.Groups["qualified"].Success)
                    return TryEvaluateQualifiedField(match.Groups["qualified"].Value, options.ExecutionContext, out var named)
                        ? ToComputeLiteral(named) : match.Value;
                string kind = match.Groups["kind"].Value, path = match.Groups["path"].Value;
                object? value;
                // 保留命名空间：参数不能借同名行键，显式字段也不能借Matrix的Value别名。
                if (kind.Equals("Parameters", StringComparison.OrdinalIgnoreCase)) value = options.ExecutionContext.Parameters.Get(path);
                else if (kind.Equals("Fields", StringComparison.OrdinalIgnoreCase)) value = options.ExecutionContext.GetCurrentFieldValue(path);
                else if (TryEvaluateQualifiedField(path, options.ExecutionContext, out object? qualified)) value = qualified;
                else if (options.ExecutionContext.CurrentMatrixCell is not null && TryEvaluateMatrixVariable(path, options, out object? matrixValue)) value = matrixValue;
                else if (options.ExecutionContext.TryGetTotalValue(path, out object? sum)) value = sum;
                else value = options.ExecutionContext.GetCurrentFieldValue(path);
                return ToComputeLiteral(value);
            }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
            // 替换裸矩阵变量时沿用单次解析；此时插入的参数/字段字符串由原字面量保护跳过。
            return ReplaceMatrixVariables(replaced, options);
        });
}
