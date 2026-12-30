using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>按当前行架构检查字段与参数引用；只分析代码区，不取数、不编译或执行脚本。</summary>
public static partial class DesignerExpressionReferences
{
    private static readonly Regex References = new(@"\b(?<kind>Fields|Parameters)\.(?<path>[\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex QualifiedField = new(@"\[\s*(?<field>[^.\[\]\r\n]+\.[^\[\]\r\n]+?)\s*\]",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>按与运行时相同的最长表名前缀规则处理带点号的数据源，保留剩余的完整字段或关系路径。</summary>
    private static ReportDataSource? FindNamedSource(ReportDocument report, string field) =>
        ReportFieldReference.FindSource(field, report.DataSources, static source => source.Name);

    /// <summary>先用原字典确定每个限定引用所属的表，再改名。跳过同前缀的其他表、字符串、注释和旧式当前行引用。</summary>
    /// <param name="report">当前设计文档。</param>
    /// <param name="source">原始数据源定义，改表名时须在更新字典前调用。</param>
    /// <param name="fieldName">待改的字段名。为空时修改表名前缀。</param>
    /// <param name="newName">新的内部名。</param>
    internal static void RenameQualified(ReportDocument report, ReportDataSource source, string? fieldName, string newName)
    {
        if (!ReportFieldReference.CanQualifySource(source.Name) ||
            fieldName is null && !ReportFieldReference.CanQualifySource(newName)) return;
        ReportFieldExpressionRewriter.Rewrite(report, (expression, _) => Rename(expression));
        DesignerState.RenameChartFilters(report, Rename);

        // 主从筛选同时引用两个源，改名时只处理限定引用，运行时不能将其改成当前行语法。
        string Rename(string expression) =>
            !expression.Contains(source.Name + ".", StringComparison.OrdinalIgnoreCase) ? expression :
            ReportTextExpressionParser.RewriteCode(expression, code => QualifiedField.Replace(code, match =>
            {
                string field = match.Groups["field"].Value;
                if (FindNamedSource(report, field) != source) return match.Value;
                string path = field[(source.Name.Length + 1)..];
                if (fieldName is null) return $"[{newName}.{path}]";
                return path.Equals(fieldName, StringComparison.OrdinalIgnoreCase) ? $"[{source.Name}.{newName}]" : match.Value;
            }));
    }

    /// <summary>仅在单行试算与行源提示的临时副本中复用当前行语法。保留其他表、注释和字符串，不回写模板。</summary>
    internal static string AsCurrentRow(ReportDocument report, string expression, string? sourceName)
    {
        if (!ReportFieldReference.CanQualifySource(sourceName)) return expression;
        return ReportTextExpressionParser.RewriteCode(expression, code =>
        {
            // 混排正文的分隔符已由外层解析器剥离，此时收到的是完整的单个字段。
            if (code == expression && IsCurrent(code)) return "Fields" + code[sourceName!.Length..];
            return QualifiedField.Replace(code, match =>
            {
                string field = match.Groups["field"].Value;
                return IsCurrent(field) ? $"[Fields{field[sourceName!.Length..]}]" : match.Value;
            });
        });

        bool IsCurrent(string field) => string.Equals(FindNamedSource(report, field)?.Name, sourceName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>获取代码区的字段路径，供显式样例检查使用，与引用诊断共用扫描规则。</summary>
    internal static IReadOnlyList<string> FieldPaths(string expression) => ReferencePaths(expression, "Fields");

    /// <summary>字段与参数路径提取共用代码区/去重政策，避免字面量或嵌套点号字段被另一套扫描误解。</summary>
    private static IReadOnlyList<string> ReferencePaths(string expression, string kind, HashSet<string>? parameterNames = null)
    {
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        List<DesignerExpressionReferenceIssue> special = [];
        HashSet<string> checkedSpecial = new(StringComparer.OrdinalIgnoreCase);
        ReportTextExpressionParser.RewriteCode(expression, code =>
        {
            // 默认风险提取复用同一原子识别；先保护特殊参数，不能把它误认成另一个已定义的短前缀。
            if (parameterNames is not null) code = MaskDeclaredSpecialReferences(code, (null, parameterNames), special, checkedSpecial);
            foreach (Match match in References.Matches(code))
                if (match.Groups["kind"].Value.Equals(kind, StringComparison.OrdinalIgnoreCase))
                    paths.Add(match.Groups["path"].Value);
            return code;
        });
        foreach (var issue in special.Where(item => item.Code == "PARAMETER_SAMPLE_IDENTIFIER_UNSUPPORTED"))
            paths.Add(issue.Reference["Parameters.".Length..]);
        return paths.ToArray();
    }

    /// <summary>返回可确定的引用问题；关联路径暂作提示，不把尚未解析的关系误判为缺失字段。</summary>
    /// <param name="report">当前模板，仅读取架构与参数定义。</param>
    /// <param name="dataSourceName">当前表达式的行源内部名称，而非显示别名。</param>
    /// <param name="expression">表达式代码；字面量和注释遵循共用解析器保护规则。</param>
    /// <returns>去重的中文诊断；这不是完整C#语法或运行时正确性证明。</returns>
    public static IReadOnlyList<DesignerExpressionReferenceIssue> Check(ReportDocument report, string? dataSourceName, string expression)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(expression);
        ReportDataSource? rowSource = report.DataSources.FirstOrDefault(item =>
            string.Equals(item.Name, dataSourceName, StringComparison.OrdinalIgnoreCase));
        bool parameterSchemaValid = DesignerParameterSchema.TryRead(report, out var parameterEntries);
        HashSet<string> parameters = parameterEntries
            .Select(entry => entry.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<DesignerExpressionReferenceIssue> issues = [];
        if (!parameterSchemaValid) issues.Add(new("PARAMETER_SCHEMA_INVALID", "Parameters", DesignerParameterSchema.ErrorMessage, true));
        HashSet<string> checkedReferences = new(StringComparer.OrdinalIgnoreCase);
        // 先按显式源名定位字典。已识别的路径整体移除，防止同名列或路径中的保留字被二次解释。
        ReportTextExpressionParser.RewriteCode(expression, code =>
        {
            string remainder = QualifiedField.Replace(code, match =>
            {
                string field = match.Groups["field"].Value;
                if (FindNamedSource(report, field) is not { } source) return match.Value;
                Inspect($"[Fields{field[source.Name.Length..]}]", source, source.Name);
                return " ";
            });
            Inspect(remainder, rowSource, "Fields");
            return code;
        });
        return issues;

        void Inspect(string code, ReportDataSource? source, string qualifier)
        {
            foreach (Match match in References.Matches(MaskDeclaredSpecialReferences(code, (source, parameters), issues, checkedReferences, qualifier)))
            {
                string path = match.Groups["path"].Value;
                bool isParameter = match.Groups["kind"].Value.Equals("Parameters", StringComparison.OrdinalIgnoreCase);
                string reference = isParameter ? match.Value : $"{qualifier}.{path}";
                if (!checkedReferences.Add(reference)) continue;
                if (isParameter)
                {
                    if (parameterSchemaValid && !parameters.Contains(path)) Add("PARAMETER_NOT_FOUND", $"参数 {path} 未定义。", true);
                }
                else if (source is null || !source.Enabled)
                    Add("FIELD_SOURCE_UNAVAILABLE", "当前数据源未绑定、不存在或已禁用，请先绑定有效数据源。", true);
                else
                {
                    if (source.Fields.Count == 0)
                    {
                        Add("FIELD_SCHEMA_UNAVAILABLE", $"数据源 {source.Name} 尚未声明字段架构，无法确定 {path} 是否存在，请由宿主提供架构或在完整预览验证。", false);
                        continue;
                    }
                    if (!path.Contains('.') && source.Fields.Count(item => item.Enabled &&
                        string.Equals(item.Name, path, StringComparison.OrdinalIgnoreCase)) > 1)
                    {
                        Add("FIELD_AMBIGUOUS", $"字段 {path} 对应多个路径，请使用完整字段路径。", true);
                        continue;
                    }
                    ReportDataField? field = source.Fields.FirstOrDefault(item =>
                        string.Equals(item.Name, path, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.Path?.Trim(), path, StringComparison.OrdinalIgnoreCase));
                    if (field is not null)
                    {
                        if (!field.Enabled) Add("FIELD_DISABLED", $"数据源 {source.Name} 的字段 {path} 已禁用。", true);
                    }
                    else if (path.Contains('.'))
                        issues.Add(InspectRelatedPath(report, source, path, reference));
                    else Add("FIELD_NOT_FOUND", $"数据源 {source.Name} 中未定义字段 {path}。", true);
                }
                void Add(string issueCode, string message, bool error) => issues.Add(new(issueCode, reference, message, error));
            }
        }
    }
}

/// <summary>设计期引用诊断，不包含任何业务样例值。</summary>
/// <param name="Code">稳定问题代码。</param>
/// <param name="Reference">触发问题的字段或参数引用。</param>
/// <param name="Message">面向模板作者的中文说明。</param>
/// <param name="IsError">是否为可确定错误；未验证关联路径仅为提示。</param>
public sealed record DesignerExpressionReferenceIssue(string Code, string Reference, string Message, bool IsError);
