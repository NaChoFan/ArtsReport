using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public static partial class DesignerExpressionReferences
{
    private static readonly Regex MatrixMembers = new(@"\b(?<owner>[A-Za-z_][A-Za-z0-9_]*)\.(?<member>[A-Za-z_][A-Za-z0-9_]*)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>矩阵正文条件先复用参数/无普通行引用检查，再预检当前三成员的名称；仅分析简单ASCII成员，不执行或证明完整C#正确。</summary>
    /// <param name="report">只读取参数定义的模板。</param>
    /// <param name="matrixName">实际正文矩阵内部名，不使用显示名或其他矩阵。</param>
    /// <param name="expression">待检查的条件，字面量及注释不当作成员；超过2048字符只追加待验证提示。</param>
    /// <returns>既有字段/参数问题及去重的成员问题；不改变保存拒绝策略。</returns>
    public static IReadOnlyList<DesignerExpressionReferenceIssue> CheckMatrixCondition(ReportDocument report, string matrixName, string expression)
    {
        ArgumentNullException.ThrowIfNull(matrixName);
        List<DesignerExpressionReferenceIssue> issues = Check(report, null, expression).ToList();
        if (expression.Length > 2048 || !DesignerMatrixConditionVariables.IsSampleName(matrixName))
        {
            issues.Add(new("MATRIX_CONDITION_REFERENCE_UNVERIFIED", matrixName, "矩阵名称或条件超出成员预检子集，请完整预览验证。", false));
            return issues;
        }
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        ReportTextExpressionParser.RewriteCode(expression, code =>
        {
            foreach (Match match in MatrixMembers.Matches(code))
            {
                // 不猜多级对象/参数路径，防止把Parameters.Group.RowIndex中的一段误认另一个矩阵。
                if (match.Index > 0 && code[match.Index - 1] == '.' || match.Index + match.Length < code.Length && code[match.Index + match.Length] == '.') continue;
                string owner = match.Groups["owner"].Value, member = match.Groups["member"].Value;
                if (owner.Equals("Fields", StringComparison.OrdinalIgnoreCase) || owner.Equals("Parameters", StringComparison.OrdinalIgnoreCase)) continue;
                bool dimension = member is "ColumnValues" or "RowValues" &&
                    Regex.IsMatch(code[(match.Index + match.Length)..], @"^\s*\[\s*[0-9]+\s*\]", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
                if (!seen.Add(match.Value + (dimension ? "[]" : ""))) continue;
                if (owner.Equals(matrixName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!dimension && !DesignerMatrixConditionVariables.IsMember(member)) issues.Add(new("MATRIX_CONDITION_MEMBER_UNSUPPORTED", match.Value,
                        "矩阵正文可访问 RowIndex、ColumnIndex、AggregateValue 以及 RowValues[层级]、ColumnValues[层级]。请使用从 0 开始的整数下标。", true));
                }
                else if (dimension || DesignerMatrixConditionVariables.IsMember(member)) issues.Add(new("MATRIX_CONDITION_OWNER_MISMATCH", match.Value,
                    $"矩阵正文条件必须引用当前矩阵内部名 {matrixName}，不能借其他矩阵的成员。", true));
            }
            return code;
        });
        return issues;
    }
}
