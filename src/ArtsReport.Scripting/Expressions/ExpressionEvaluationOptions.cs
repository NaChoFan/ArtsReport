using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>
/// 表示表达式求值选项。
/// </summary>
public sealed class ExpressionEvaluationOptions
{
    /// <summary>
    /// 获取或设置报表运行上下文。
    /// </summary>
    public ReportExecutionContext ExecutionContext { get; set; } = new();

    /// <summary>本次求值的页码文本格式化方法。参数为逻辑页码和可选总页数，PageN 不传总页数，PageNofM 传入当前统计值。未指定时沿用英文格式。</summary>
    public Func<int, int?, string>? FormatPageNumber { get; set; }

    /// <summary>
    /// 获取或设置是否拒绝基础求值器实际执行的算术所产生的NaN/无穷大。
    /// 默认false保持System.Data常量值和类型兼容；不验证未执行的短路分支或Roslyn脚本，也不代替最终值校验。
    /// </summary>
    public bool RequireFiniteBasicArithmetic { get; set; }
}
