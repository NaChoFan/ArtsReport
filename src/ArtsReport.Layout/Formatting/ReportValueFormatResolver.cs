using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>文本/单元格/Matrix统一值显示；不修改区域、源数据或Excel格式。</summary>
internal static class ReportValueFormatResolver
{
    /// <summary>静态配置检查不猜测值类型，禁止同一对象配置两种原生显示策略。</summary>
    internal static void Validate(ReportNumberFormat? number, ReportValueFormat? value)
    {
        if ((value?.GetValidationError(number) ?? number?.GetValidationError()) is string error)
            throw new ReportLayoutException(error);
    }

    /// <summary>沿用原生Custom格式化和TimeSpan可解析时转时间的规则；非法实际值格式明确报错。</summary>
    internal static string Format(object? value, ReportNumberFormat? number, ReportValueFormat? display)
    {
        Validate(number, display);
        if (display is null) return number is null ? Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty : ReportNumberFormatResolver.Format(value, number);
        if (value is DBNull) value = null;
        // BooleanFormat只匹配真实bool；null由文本NullValue入口先处理，直接调用也不泄漏空引用。
        if (display.Kind == ReportValueFormatKind.Boolean)
            return value is bool boolean ? (boolean ? display.TrueText : display.FalseText) : value?.ToString() ?? string.Empty;
        if (value is TimeSpan span && TryGetTimeSpanClock(span, out DateTime time)) value = time;
        // 浏览器 ICU 的简体中文长日期附带星期，Windows 报表的日期控件只显示年月日。
        // 限定到此区域和原生 Date 的标准长格式，不改变自定义格式、其他语言或宿主显式配置。
        if (OperatingSystem.IsBrowser() && display.Kind == ReportValueFormatKind.Date && display.Format == "D"
            && CultureInfo.CurrentCulture.Name.Equals("zh-CN", StringComparison.OrdinalIgnoreCase))
            return string.Format(CultureInfo.CurrentCulture, "{0:yyyy年M月d日}", value);
        try { return string.Format(CultureInfo.CurrentCulture, "{0:" + display.Format + "}", value); }
        catch (FormatException) { throw new ReportLayoutException($"原生{display.Kind}显示格式“{display.Format}”不适用于当前表达式值。"); }
    }

    /// <summary>原生Custom的TimeSpan可解析时间分支唯一入口；仅有显示配置时调用，不截掉长时长的天数。</summary>
    internal static bool TryGetTimeSpanClock(TimeSpan span, out DateTime time)
        => DateTime.TryParse(span.ToString(), CultureInfo.CurrentCulture, DateTimeStyles.None, out time);
}
