namespace ArtsReport.Core;

/// <summary>数值的区域化显示配置，与结构化导出的Excel格式字符串独立。</summary>
public sealed class ReportNumberFormat
{
    /// <summary>获取或设置是否显示货币；与Percent不能同时启用。</summary>
    public bool Currency { get; set; }
    /// <summary>获取或设置是否使用百分比显示，比例0.12显示为12%；不改变原数值，与Currency互斥。</summary>
    public bool Percent { get; set; }
    /// <summary>获取或设置非区域百分比符号，允许空串；自定义符号可能不具备结构化Excel等价表示。</summary>
    public string PercentSymbol { get; set; } = "%";
    /// <summary>获取或设置是否使用当前区域的分隔符、符号和模式；小数位配置始终生效。</summary>
    public bool UseLocale { get; set; } = true;
    /// <summary>获取或设置小数位数，范围0至99；空表示当前区域默认。</summary>
    public int? DecimalDigits { get; set; }
    /// <summary>获取或设置非区域模式的小数分隔符。</summary>
    public string DecimalSeparator { get; set; } = ".";
    /// <summary>获取或设置非区域模式的三位数字组分隔符，空字符串关闭分组。</summary>
    public string GroupSeparator { get; set; } = ",";
    /// <summary>获取或设置非区域模式的货币符号。</summary>
    public string CurrencySymbol { get; set; } = "$";
    /// <summary>获取或设置非区域模式的货币/百分比正数模式，范围0至3。</summary>
    public int PositivePattern { get; set; }
    /// <summary>获取或设置非区域模式的负数模式，普通数0至4，货币0至15，百分比0至11。</summary>
    public int NegativePattern { get; set; }

    /// <summary>静态检查数值显示配置，返回中文错误；合法时返回空，不修改配置或读取系统区域。</summary>
    /// <returns>首个配置错误；未参与区域模式的字段不按自定义模式检查。</returns>
    public string? GetValidationError()
    {
        if (Currency && Percent) return "货币与百分比显示不能同时启用。";
        if (DecimalDigits is < 0 or > 99) return "数字格式的小数位必须为0至99，留空使用区域默认。";
        if (UseLocale) return null;
        if (string.IsNullOrEmpty(DecimalSeparator) || GroupSeparator is null || (Percent ? PercentSymbol is null : CurrencySymbol is null))
            return "数字格式的小数分隔符不能为空，组分隔符和货币符号不能为null。";
        if (((Currency || Percent) && PositivePattern is < 0 or > 3) || NegativePattern < 0 || NegativePattern > (Percent ? 11 : Currency ? 15 : 4))
            return "数字格式正负数模式无效：货币/百分比正模式0至3，货币负模式0至15、百分比0至11，普通数0至4。";
        return null;
    }
}
