using System.Globalization;
using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>日期与数字格式共用的Excel区域码解析，保持已有具体区域及失败边界。</summary>
internal static class OdsFormatLocale
{
    /// <summary>按ODF19.360输出区域属性：简单区域只用语言/地区，额外文字体系或变体保留完整RFC。</summary>
    /// <param name="culture">前缀已验证的具体区域，不推断当前线程区域。</param>
    /// <returns>本次数据定义独立使用的区域属性；日期、时间与数字共用同一规则。</returns>
    internal static IEnumerable<XAttribute> Attributes(CultureInfo culture)
    {
        string language = culture.TwoLetterISOLanguageName, country = new RegionInfo(culture.Name).TwoLetterISORegionName;
        yield return new(Number + "language", language); yield return new(Number + "country", country);
        string? script = culture.Name.Split('-').Skip(1).FirstOrDefault(part => part.Length == 4 && part.All(char.IsAsciiLetter));
        if (script is not null) yield return new(Number + "script", script);
        // language/country不能承载文字体系或变体时才使用完整RFC，避免简单en-US等冗余属性违反正文。
        if (!culture.Name.Equals(language + "-" + country, StringComparison.OrdinalIgnoreCase))
            yield return new(Number + "rfc-language-tag", culture.Name);
    }

    /// <summary>消费可空的[$-LCID]前缀；未指定前缀保留输入，未知/中性区域返回失败。</summary>
    /// <param name="format">成功时移除唯一首部区域码。</param>
    /// <param name="culture">具体区域；没有前缀时为null。</param>
    /// <returns>旧解析规则是否接受该前缀。</returns>
    internal static bool ReadPrefix(ref string format, out CultureInfo? culture)
    {
        culture = null;
        if (!format.StartsWith("[$-", StringComparison.Ordinal)) return true;
        int end = format.IndexOf(']');
        if (end < 4 || !int.TryParse(format.AsSpan(3, end - 3), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int locale)) return false;
        try { culture = CultureInfo.GetCultureInfo(locale); }
        catch (CultureNotFoundException) { return false; }
        if (culture.IsNeutralCulture || culture.Equals(CultureInfo.InvariantCulture)) return false;
        format = format[(end + 1)..]; return true;
    }
}
