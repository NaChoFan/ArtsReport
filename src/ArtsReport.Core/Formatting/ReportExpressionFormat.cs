namespace ArtsReport.Core;

/// <summary>文本后续表达式的独立显示策略；两个策略都为空表示General，不能同时启用。</summary>
public sealed class ReportExpressionFormat
{
    /// <summary>获取或设置数字/货币/百分比显示策略，与ValueFormat互斥，不是Excel格式码。</summary>
    public ReportNumberFormat? NumberFormat { get; set; }

    /// <summary>获取或设置日期/时间/自定义/布尔显示策略；空与无NumberFormat共同表示默认显示。</summary>
    public ReportValueFormat? ValueFormat { get; set; }

    /// <summary>检查本位置配置，不求值、不修改数据或其它位置的策略。</summary>
    /// <returns>配置错误中文说明，合法时为空。</returns>
    public string? GetValidationError() => ValueFormat?.GetValidationError(NumberFormat) ?? NumberFormat?.GetValidationError();
}
