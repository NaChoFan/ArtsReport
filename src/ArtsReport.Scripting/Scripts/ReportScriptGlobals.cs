using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>
/// 表示传递给 C# 脚本的全局变量。
/// </summary>
public sealed class ReportScriptGlobals
{
    /// <summary>
    /// 初始化 <see cref="ReportScriptGlobals"/> 类的新实例。
    /// </summary>
    /// <param name="context">报表运行上下文。</param>
    public ReportScriptGlobals(ReportExecutionContext context)
    {
        Context = context;
    }

    internal ReportScriptGlobals(ReportExecutionContext context, IReportScriptHost? host) : this(context) => _host = host;
    private IReportScriptHost? _host;
    internal IReportScriptHost? Host => _host;
    internal void SetHost(IReportScriptHost? host) => _host = host;


    /// <summary>
    /// 获取报表运行上下文。
    /// </summary>
    public ReportExecutionContext Context { get; internal set; }

    /// <summary>当前可信宿主；独立脚本未注入时明确拒绝，不反射穿透模块层级。</summary>
    public IReportScriptHost Report => _host ?? throw new InvalidOperationException("当前脚本没有报表宿主。");

    /// <summary>读取指定活动源字段，不猜测其他表第一行；关系路径可显式使用Context.GetCurrentFieldValue。</summary>
    public object? GetReportField(string sourceName, string fieldName)
    {
        string? internalName = _host?.Document.DataSources.FirstOrDefault(source =>
            string.Equals(source.Name, sourceName, StringComparison.OrdinalIgnoreCase) || string.Equals(source.Alias, sourceName, StringComparison.OrdinalIgnoreCase))?.Name;
        if (!string.Equals(Context.CurrentDataSourceName, internalName ?? sourceName, StringComparison.OrdinalIgnoreCase))
            throw new ReportExpressionException("表达式引用的数据源不是当前活动数据行，请明确指定关系导航。");
        return Context.GetCurrentFieldValue(fieldName);
    }

    /// <summary>
    /// 获取报表参数集合。
    /// </summary>
    public ReportParameterBag Parameters => Context.Parameters;

    /// <summary>
    /// 获取当前数据行。
    /// </summary>
    public ReportDataRow? Row => Context.CurrentRow;

    /// <summary>当前逻辑页码，随布局分组重置。</summary>
    public int Page => Context.CurrentPageNumber;

    /// <summary>当前绝对物理页码。</summary>
    public int AbsolutePage => Context.AbsolutePageNumber;

    /// <summary>当前分页上下文已计算的总页数。</summary>
    public int TotalPages => Context.TotalPages;

    /// <summary>按当前区域的默认分组和小数位显示数值，字符串原样保留，空值显示为空串。</summary>
    /// <param name="value">脚本或报表字段的原始值。</param>
    /// <returns>与基础表达式相同的区域化文字。</returns>
    public string FormatNumber(object? value) => ReportNumberFunction.Format(value, null);

    /// <summary>仅覆盖本次显示的小数位，保留当前区域的分组和负数模式。</summary>
    /// <param name="value">脚本或报表字段的原始值，不将数字字符串转为数值。</param>
    /// <param name="decimalDigits">小数位数，范围为 0 到 99。</param>
    /// <returns>格式化后的文字，空值显示为空串。</returns>
    /// <exception cref="ReportExpressionException">小数位数越界。</exception>
    public string FormatNumber(object? value, int decimalDigits) => ReportNumberFunction.Format(value, decimalDigits);
}
