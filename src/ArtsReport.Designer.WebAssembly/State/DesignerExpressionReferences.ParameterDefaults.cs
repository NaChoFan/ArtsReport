using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public static partial class DesignerExpressionReferences
{
    /// <summary>提示已引用默认参数的声明类型/值错误；复用核心解析器，只读且不输出值，不强行阻止应用保存。</summary>
    /// <param name="report">提供参数声明的模板，不读取宿主本次覆盖值。</param>
    /// <param name="expression">沿既有代码区引用扫描提取参数完整路径。</param>
    /// <returns>已引用非法默认值的错误提示；未引用默认值仍会在正式创建完整参数袋时检查。</returns>
    public static IReadOnlyList<DesignerExpressionReferenceIssue> DescribeDefaultParameterRisks(ReportDocument report, string expression)
    {
        ArgumentNullException.ThrowIfNull(report); ArgumentNullException.ThrowIfNull(expression);
        // 非法参数树由统一引用诊断说明，不挑部分定义推测默认值；核心运行契约保持拒绝。
        if (!DesignerParameterSchema.TryRead(report, out var entries)) return [];
        var parameters = entries.ToDictionary(entry => entry.FullName, entry => entry.Parameter, StringComparer.OrdinalIgnoreCase);
        List<DesignerExpressionReferenceIssue> issues = [];
        foreach (string path in ReferencePaths(expression, "Parameters", parameters.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase)))
        {
            if (!parameters.TryGetValue(path, out var parameter)) continue;
            try { _ = ReportParameterDefaultValue.Parse(parameter); }
            catch (FormatException)
            {
                issues.Add(new("PARAMETER_DEFAULT_INVALID", "Parameters." + path,
                    $"参数 {path} 的默认值不符合声明类型、固定格式或范围；请修正参数定义后重新试算和完整预览。", true));
            }
        }
        return issues;
    }

}
