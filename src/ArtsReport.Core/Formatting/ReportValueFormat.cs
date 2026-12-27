namespace ArtsReport.Core;

/// <summary>表达式结果的日期/时间/自定义及布尔显示配置，与Excel格式及数字区域配置独立。</summary>
public sealed class ReportValueFormat
{
    /// <summary>获取或设置原生格式类型；日期/时间/自定义共用.NET格式化，Boolean只映射真实bool，不强制转换字符串。</summary>
    public ReportValueFormatKind Kind { get; set; } = ReportValueFormatKind.Custom;

    /// <summary>获取或设置.NET值格式，例如yyyy-MM-dd、HH:mm:ss、N2；不是Excel码，Boolean类型不消费此字段。</summary>
    public string Format { get; set; } = "G";

    /// <summary>获取或设置Boolean格式真实true的显示文字，默认True；空字符串和空白均合法，不作为表达式执行。</summary>
    public string TrueText { get; set; } = "True";

    /// <summary>获取或设置Boolean格式真实false的显示文字，默认False；非布尔值不使用该映射。</summary>
    public string FalseText { get; set; } = "False";

    /// <summary>检查配置和互斥性，不求值或推断表达式返回类型；实际格式合法性由运行值决定。</summary>
    /// <param name="numberFormat">另一种数值显示配置；同时设置两种显示策略不合法。</param>
    /// <returns>中文错误；合法时为空。</returns>
    public string? GetValidationError(ReportNumberFormat? numberFormat = null)
    {
        if (!Enum.IsDefined(Kind)) return "日期/自定义显示格式类型无效。";
        if (Format is null) return "日期/自定义显示格式不能为null；空字符串表示默认显示。";
        if (Kind == ReportValueFormatKind.Boolean && (TrueText is null || FalseText is null)) return "布尔显示文字不能为null；空字符串表示不显示该值。";
        return numberFormat is not null ? "原生数值显示与日期/自定义显示不能同时启用。" : null;
    }
}

/// <summary>原生值格式种类；日期和时间按Custom规则执行，Boolean按真实类型映射，保存意图供模板往返及编辑器使用。</summary>
public enum ReportValueFormatKind
{
    /// <summary>任意运行值的.NET自定义显示，默认G。</summary>
    Custom,
    /// <summary>日期显示，原生导入缺少Format.Format时默认d。</summary>
    Date,
    /// <summary>时间显示，原生导入缺少Format.Format时默认t。</summary>
    Time,
    /// <summary>真实布尔值按TrueText/FalseText显示，其他实际类型保持其ToString结果。</summary>
    Boolean,
}
