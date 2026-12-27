namespace ArtsReport.Scripting;

/// <summary>
/// 定义报表表达式求值器。
/// </summary>
public interface IReportExpressionEvaluator
{
    /// <summary>
    /// 计算表达式结果。
    /// </summary>
    /// <param name="expression">表达式文本。</param>
    /// <param name="options">表达式求值选项。</param>
    /// <returns>表达式结果。</returns>
    object? Evaluate(string expression, ExpressionEvaluationOptions options);
}
