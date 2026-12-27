using System.Text.Json;
using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public static partial class DesignerExpressionSample
{
    /// <summary>显式提供一个合成Matrix正文聚合帧，沿同一安全核心试算布尔条件；不读取行源、不计算真实聚合。</summary>
    /// <param name="report">仅提供参数默认值的模板，不读取其注册对象、数据源或布局。</param>
    /// <param name="matrixName">当前矩阵内部名称；本试算子集限定最长128字符的ASCII标识符，不从JSON推测。</param>
    /// <param name="expression">受限基础条件，可用当前矩阵的RowIndex/ColumnIndex/AggregateValue及帧内Value聚合别名；不接受Fields或任意脚本。</param>
    /// <param name="sampleJson">只含AggregateValue（有限数值或null）、RowIndex及ColumnIndex（非负Int32）的显式JSON对象，三项必填，不保存。</param>
    /// <param name="cancellationToken">开始与求值前取消；取消不作为试算失败返回。</param>
    /// <returns>真实bool结果或中文说明；false也是成功，不证明实际聚合、角色或分页上下文正确。</returns>
    public static Task<DesignerExpressionSampleResult> EvaluateMatrixConditionAsync(ReportDocument report, string matrixName,
        string expression, string sampleJson, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(matrixName);
        return EvaluateCoreAsync(report, (null, expression, sampleJson, true, matrixName), cancellationToken);
    }

    /// <summary>仅在代码区用当前矩阵允许的三项成员生成占位符；不授权其他名称、成员或反射调用。</summary>
    private static Regex? CreateMatrixVariablePattern(string name)
    {
        if (!DesignerMatrixConditionVariables.IsSampleName(name)) return null;
        string member = Regex.Escape(name) + @"\.(?:" + string.Join("|", DesignerMatrixConditionVariables.Members.Select(item => Regex.Escape(item.Name))) + @")\b";
        return new(@"\[\s*(?:" + member + @"|Value)\s*\]|\b" + member + @"|\bValue\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }

    /// <summary>仅代码区的独立Value短名可作矩阵占位；参数/字段的.Value成员及多级链保持原文。</summary>
    private static string ReplaceMatrixSampleVariables(Regex pattern, string code) => pattern.Replace(code, match =>
        match.Value.Equals("Value", StringComparison.OrdinalIgnoreCase)
        && (match.Index > 0 && code[match.Index - 1] == '.' || match.Index + match.Length < code.Length && code[match.Index + match.Length] == '.')
            ? match.Value : "0");

    /// <summary>严格读取作者给出的聚合快照，不把缺失默认为0/null、不接任意行数据或附加属性。</summary>
    private static (MatrixCellExecutionContext? Frame, string? Error) ReadMatrixSampleFrame(JsonElement root, string name)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        double? aggregate = null; int row = 0, column = 0;
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (!names.Add(property.Name)) return (null, "矩阵样例属性不能重复（忽略大小写）。");
            JsonElement value = property.Value;
            switch (property.Name.ToLowerInvariant())
            {
                case "aggregatevalue":
                    if (value.ValueKind == JsonValueKind.Null) break;
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number))
                        return (null, "AggregateValue必须是有限JSON数值或显式null，不能是文本或布尔值。");
                    aggregate = number; break;
                case "rowindex":
                case "columnindex":
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int index) || index < 0)
                        return (null, "RowIndex和ColumnIndex必须是从0起的非负Int32整数。");
                    if (property.Name.Equals("RowIndex", StringComparison.OrdinalIgnoreCase)) row = index; else column = index;
                    break;
                default: return (null, "矩阵样例只能包含AggregateValue、RowIndex和ColumnIndex，不接受普通行字段或其他属性。");
            }
        }
        if (names.Count != 3) return (null, "矩阵样例必须显式提供AggregateValue、RowIndex和ColumnIndex三项；缺失不能代替0或null。");
        return (new() { Name = name, AggregateValue = aggregate, RowIndex = row, ColumnIndex = column }, null);
    }
}
