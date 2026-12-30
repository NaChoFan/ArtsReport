namespace ArtsReport.Data;

/// <summary>指定本次取数对缺少直接字段的处理方式，策略不写入模板。</summary>
public enum ReportBindingMode
{
    /// <summary>默认保护声明式汇总直接引用的已启用字段。缺少普通展示字段时保留原有空白行为。</summary>
    Totals,

    /// <summary>额外检查所有启用的直接输入列和传入的参数名称，适用于固定格式的业务单据。</summary>
    Strict,

    /// <summary>兼容旧模板，将未传入的列按原有空值规则处理。字段类型和输入格式仍须合法。</summary>
    Compatible
}
