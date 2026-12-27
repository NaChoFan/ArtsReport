using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public static partial class DesignerExpressionReferences
{
    private static readonly Regex AtomicReference = new(@"\[\s*(?<kind>Fields|Parameters)\.(?<path>[^\[\]\r\n]+?)\s*\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    // 现有算术引用根首字符只接受字母/下划线；后续数字段可保留，不能把数字物理键直接当兼容根名。
    private static readonly Regex OrdinaryReferencePath = new(@"\A[\p{L}_][\p{L}\p{N}_]*(?:\.[\p{L}\p{N}_]+)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>只在代码区原子引用精确匹配已声明特殊键时避免前缀误报；不是另一套求值器或语法授权。</summary>
    private static string MaskDeclaredSpecialReferences(string code, (ReportDataSource? Source, HashSet<string> Parameters) schema,
        List<DesignerExpressionReferenceIssue> issues, HashSet<string> checkedReferences, string qualifier = "Fields")
    {
        var (source, parameters) = schema;
        return AtomicReference.Replace(code, match =>
        {
            string path = match.Groups["path"].Value.Trim();
            if (OrdinaryReferencePath.IsMatch(path)) return match.Value;
            if (match.Groups["kind"].Value.Equals("Parameters", StringComparison.OrdinalIgnoreCase))
            {
                if (!parameters.Contains(path)) return match.Value;
                string parameterReference = "Parameters." + path;
                if (checkedReferences.Add(parameterReference))
                    issues.Add(new("PARAMETER_SAMPLE_IDENTIFIER_UNSUPPORTED", parameterReference,
                        $"参数 {path} 已定义，但该名称形状不在安全试算子集内。建议使用字母/下划线开头的内部Name（如Threshold），单位/说明保留在DisplayName；已有模板和宿主传参键应同步核对，或用完整预览验证。", false));
                return new string(' ', match.Length);
            }
            if (source is null || !source.Enabled || source.Fields.Count == 0) return match.Value;
            var fields = source.Fields.Where(field => string.Equals(field.Name, path, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(field.Path?.Trim(), path, StringComparison.OrdinalIgnoreCase)).ToArray();
            // 不把未知表达式中的运算符猜成字段名；没有精确声明时仍沿原诊断流程。
            if (fields.Length == 0) return match.Value;
            string reference = qualifier + "." + path;
            if (checkedReferences.Add(reference))
            {
                if (!fields.Any(field => field.Enabled))
                    issues.Add(new("FIELD_DISABLED", reference, $"数据源 {source.Name} 的字段 {path} 已禁用。", true));
                else if (!path.Contains('.') && fields.Count(field => field.Enabled &&
                    string.Equals(field.Name, path, StringComparison.OrdinalIgnoreCase)) > 1)
                    issues.Add(new("FIELD_AMBIGUOUS", reference, $"字段 {path} 对应多个路径，请使用唯一内部名。", true));
                else
                    issues.Add(new("FIELD_SAMPLE_IDENTIFIER_UNSUPPORTED", reference,
                        $"字段 {path} 已声明，但该名称形状不在安全试算子集内。建议使用字母/下划线开头的内部Name（如Amount），并将物理业务键保留在Path；已有模板请同步核对引用，或用完整预览验证。", false));
            }
            // 用等长空白屏蔽整个已识别原子，普通扫描不能再次把金额(元)截成金额或扫描键内其他前缀。
            return new string(' ', match.Length);
        });
    }
}
