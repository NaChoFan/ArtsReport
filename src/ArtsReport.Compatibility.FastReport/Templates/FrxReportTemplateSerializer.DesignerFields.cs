using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>
    /// 将设计器工作副本中可以确定行来源的 Fields 引用补全为数据源内部名。
    /// 保留已有显式引用、脚本、字面量及无唯一行源的引用，不访问数据或改变带绑定。
    /// </summary>
    /// <param name="report">已经导入或经 JSON 中转的 FRX 设计副本。就地更新，宿主不得传入正在运行的报表。</param>
    /// <exception cref="ArgumentNullException">没有提供设计副本。</exception>
    public static void QualifyDesignerFields(ReportDocument report) =>
        ReportFieldExpressionRewriter.Rewrite(report, QualifyExpression);

    /// <summary>仅在表达式代码区恢复源名，复用 FRX 写出对引号、注释和特殊源名的处理。</summary>
    /// <param name="expression">独立表达式，允许无括号的直接字段。</param>
    /// <param name="source">实际行源；没有可靠来源时不改写。</param>
    /// <returns>含原始字段路径的表达式。</returns>
    private static string QualifyExpression(string expression, string? source)
    {
        if (!expression.Contains("Fields.", StringComparison.OrdinalIgnoreCase) ||
            !ReportFieldReference.CanQualifySource(source)) return expression;
        string restored = RestoreFieldReferences(expression, source);
        return restored.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase)
            ? source + restored["Fields".Length..] : restored;
    }
}
