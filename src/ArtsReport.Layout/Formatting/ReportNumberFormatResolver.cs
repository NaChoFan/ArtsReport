using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>使用独立区域快照进行数字/货币/百分比显示，生成可表达的Excel模式，不改变线程区域或原值。</summary>
internal static class ReportNumberFormatResolver
{
    /// <summary>非数值按原字符串呈现，数值使用NumberFormatInfo而非把Excel格式作为.NET格式。</summary>
    public static string Format(object? value, ReportNumberFormat format)
    {
        NumberFormatInfo info = CreateInfo(format);
        return TryGetNumericValue(value, out _) ? string.Format(info, format.Percent ? "{0:P}" : format.Currency ? "{0:C}" : "{0:N}", value)
            : Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
    }

    /// <summary>只接受真实CLR数值，不把数字字符串强制转数；非有限值不能发布为Office数值。</summary>
    public static bool TryGetNumericValue(object? value, out double number)
    {
        number = 0;
        if (value is not (byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal)) return false;
        number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (!double.IsFinite(number)) throw new ReportLayoutException("数字格式的运行值必须为有限数值。");
        return true;
    }

    /// <summary>为标准分隔符与三位分组生成正负模式；无法表示的自定义规则返回空，保留显示文本。</summary>
    public static string? ExcelFormat(ReportNumberFormat format)
    {
        NumberFormatInfo info = CreateInfo(format);
        string separator = DecimalSeparator(format, info);
        string group = GroupSeparator(format, info);
        int[] groups = format.Percent ? info.PercentGroupSizes : format.Currency ? info.CurrencyGroupSizes : info.NumberGroupSizes;
        // Excel百分号既负责缩放也会显示符号，任意自定义符号不能简单用引号替换而保持原始比例。
        if (format.Percent && info.PercentSymbol != "%") return null;
        if (groups.Length != 1 || groups[0] != 3) return null;
        CultureInfo? locale = format.UseLocale ? CultureInfo.CurrentCulture : new[] { "en-US", "de-DE", "fr-FR" }
            .Select(CultureInfo.GetCultureInfo).FirstOrDefault(culture =>
                DecimalSeparator(format, culture.NumberFormat) == separator &&
                (string.IsNullOrEmpty(group) || GroupSeparator(format, culture.NumberFormat) == group));
        if (locale?.Equals(CultureInfo.InvariantCulture) == true) locale = CultureInfo.GetCultureInfo("en-US");
        if (locale is null) return null;
        NumberFormatInfo standard = CultureInfo.GetCultureInfo(locale.Name).NumberFormat;
        if (separator != DecimalSeparator(format, standard) || (!string.IsNullOrEmpty(group) && group != GroupSeparator(format, standard))) return null;
        int digits = DecimalDigits(format, info);
        string number = (string.IsNullOrEmpty(group) ? "0" : "#,##0") + (digits > 0 ? "." + new string('0', digits) : "");
        string symbol = Literal(info.CurrencySymbol);
        string minus = info.NegativeSign == "-" ? "-" : Literal(info.NegativeSign);
        string positive = number;
        string negative = info.NumberNegativePattern switch { 0 => $"({number})", 1 => $"{minus}{number}", 2 => $"{minus} {number}", 3 => $"{number}{minus}", _ => $"{number} {minus}" };
        if (format.Percent)
        {
            positive = info.PercentPositivePattern switch { 0 => number + " %", 1 => number + "%", 2 => "%" + number, _ => "% " + number };
            string[] patterns = [$"{minus}{number} %", $"{minus}{number}%", $"{minus}%{number}", $"%{minus}{number}", $"%{number}{minus}", $"{number}{minus}%", $"{number}%{minus}", $"{minus}% {number}", $"{number} %{minus}", $"% {number}{minus}", $"% {minus}{number}", $"{number}{minus} %"];
            negative = patterns[info.PercentNegativePattern];
        }
        else if (format.Currency)
        {
            positive = info.CurrencyPositivePattern switch { 0 => symbol + number, 1 => number + symbol, 2 => symbol + " " + number, _ => number + " " + symbol };
            string[] patterns = [$"({symbol}{number})", $"{minus}{symbol}{number}", $"{symbol}{minus}{number}", $"{symbol}{number}{minus}", $"({number}{symbol})", $"{minus}{number}{symbol}", $"{number}{minus}{symbol}", $"{number}{symbol}{minus}", $"{minus}{number} {symbol}", $"{minus}{symbol} {number}", $"{number} {symbol}{minus}", $"{symbol} {number}{minus}", $"{symbol} {minus}{number}", $"{number}{minus} {symbol}", $"({symbol} {number})", $"({number} {symbol})", $"{symbol}{minus} {number}"];
            negative = patterns[info.CurrencyNegativePattern];
        }
        string prefix = $"[$-{locale.LCID:X}]";
        return prefix + positive + ";" + prefix + negative;
    }

    /// <summary>把符号/自定义负号作为Excel字面量引用，避免分号、引号或反斜杠改变数字格式语法。</summary>
    private static string Literal(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>按实际显示类型读取区域字段，避免Excel与显示分别使用不同种类分隔符。</summary>
    private static string DecimalSeparator(ReportNumberFormat format, NumberFormatInfo info) => format.Percent ? info.PercentDecimalSeparator : format.Currency ? info.CurrencyDecimalSeparator : info.NumberDecimalSeparator;
    /// <summary>读取对应类型组分隔符。</summary>
    private static string GroupSeparator(ReportNumberFormat format, NumberFormatInfo info) => format.Percent ? info.PercentGroupSeparator : format.Currency ? info.CurrencyGroupSeparator : info.NumberGroupSeparator;
    /// <summary>读取对应类型的小数位快照。</summary>
    private static int DecimalDigits(ReportNumberFormat format, NumberFormatInfo info) => format.Percent ? info.PercentDecimalDigits : format.Currency ? info.CurrencyDecimalDigits : info.NumberDecimalDigits;

    /// <summary>验证并构造每次调用专用快照，UseLocale仅覆盖小数位，不能误覆盖区域符号或负数模式。</summary>
    private static NumberFormatInfo CreateInfo(ReportNumberFormat format)
    {
        if (format.GetValidationError() is string error) throw new ReportLayoutException(error);
        NumberFormatInfo info = (NumberFormatInfo)CultureInfo.CurrentCulture.NumberFormat.Clone();
        if (format.UseLocale)
        {
            if (format.DecimalDigits is int localeDigits)
            { if (format.Percent) info.PercentDecimalDigits = localeDigits; else if (format.Currency) info.CurrencyDecimalDigits = localeDigits; else info.NumberDecimalDigits = localeDigits; }
            return info;
        }
        int digits = format.DecimalDigits ?? DecimalDigits(format, info);
        // 非区域模式必须从标准基线开始，不能偷偷继承宿主自定义负号或其他区域字段。
        info = new NumberFormatInfo();
        if (format.Percent)
        {
            info.PercentDecimalDigits = digits; info.PercentDecimalSeparator = format.DecimalSeparator;
            info.PercentGroupSeparator = format.GroupSeparator; info.PercentGroupSizes = [3];
            info.PercentSymbol = format.PercentSymbol; info.PercentPositivePattern = format.PositivePattern; info.PercentNegativePattern = format.NegativePattern;
        }
        else if (format.Currency)
        {
            info.CurrencyDecimalDigits = digits; info.CurrencyDecimalSeparator = format.DecimalSeparator;
            info.CurrencyGroupSeparator = format.GroupSeparator; info.CurrencyGroupSizes = [3];
            info.CurrencySymbol = format.CurrencySymbol; info.CurrencyPositivePattern = format.PositivePattern; info.CurrencyNegativePattern = format.NegativePattern;
        }
        else
        {
            info.NumberDecimalDigits = digits; info.NumberDecimalSeparator = format.DecimalSeparator;
            info.NumberGroupSeparator = format.GroupSeparator; info.NumberGroupSizes = [3]; info.NumberNegativePattern = format.NegativePattern;
        }
        return info;
    }
}
