using System.Globalization;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>日期代码转换保留.NET语义，不通过大小写替换混淆月/分钟和原生舍入精度。</summary>
public sealed class DateExcelFormatResolverTests
{
    /// <summary>常见数值/名称/时间/标准/字面量模式进入原生Excel日期，来源区域快照保持。</summary>
    [Theory]
    [InlineData("yyyy-MM-dd", "yyyy\"-\"mm\"-\"dd")]
    [InlineData("yyyyMMdd", "yyyymmdd")]
    [InlineData("HH:mm:ss", "hh\":\"mm\":\"ss")]
    [InlineData("HH:mm:ss.fff", "hh\":\"mm\":\"ss.000")]
    [InlineData("hh:mm:ss tt", "hh\":\"mm\":\"ss\" \"AM/PM")]
    [InlineData("dddd, MMMM dd yyyy", "dddd")]
    [InlineData("yyyy-MM-dd'T'HH:mm:ss", "\"T\"")]
    [InlineData("yyyy'年'MM'月'dd'日'", "\"年\"")]
    [InlineData("yyyy\\Mdd", "yyyy\"M\"dd")]
    [InlineData("d", "yyyy")]
    [InlineData("D", "dddd")]
    [InlineData("G", "AM/PM")]
    [InlineData("s", "\"T\"")]
    public void SupportedPatternsHaveExplicitCode(string pattern, string expectedPart)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            string? code = DateExcelFormatResolver.ExcelFormat(pattern, new DateTime(2024, 5, 20, 13, 14, 0));
            Assert.NotNull(code); Assert.StartsWith("[$-409]", code); Assert.Contains(expectedPart, code);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>UTC/时区、12/24混用、可选小数和歧义分钟保持文本，不声称Excel等价。</summary>
    [Theory]
    [InlineData("o")] [InlineData("u")] [InlineData("r")]
    [InlineData("yyyy-MM-dd zzz")] [InlineData("yyyy-MM-dd K")]
    [InlineData("HH:mm:ss.FFF")] [InlineData("ss.ffff")]
    [InlineData("hh:mm")] [InlineData("HH:mm:ss tt")]
    [InlineData("mm")] [InlineData("HH:MM")]
    public void NonEquivalentPatternsRemainFallback(string pattern)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Null(DateExcelFormatResolver.ExcelFormat(pattern, new DateTime(2024, 5, 20, 13, 14, 0)));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>区域短日期按快照展开，不强行固定为美国日期顺序。</summary>
    [Theory]
    [InlineData("en-US", "409")] [InlineData("de-DE", "407")] [InlineData("fr-FR", "40C")]
    public void StandardDateExpandsActualCulture(string name, string locale)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            Assert.StartsWith($"[$-{locale}]", DateExcelFormatResolver.ExcelFormat("d", new DateTime(2024, 5, 20)));
            Assert.Equal(name, CultureInfo.CurrentCulture.Name);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>未显示低位不能用Excel舍入假装.NET字段截取，精确单位才结构化。</summary>
    [Theory]
    [InlineData("HH:mm:ss.fff", 1239000)] [InlineData("HH:mm:ss", 9000000)] [InlineData("HH:mm", 10000000)]
    public void PrecisionMismatchFallsBack(string pattern, long ticks)
    {
        Assert.Null(DateExcelFormatResolver.ExcelFormat(pattern, new DateTime(2024, 5, 20, 13, 14, 0).AddTicks(ticks)));
    }

    /// <summary>非公历和被用户修改的名称不映射成标准LCID；早期星期名避开Excel1900闰年错误。</summary>
    [Fact]
    public void CalendarNamesAndEarlyWeekdayAreNotFalselyEquivalent()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
            var names = culture.DateTimeFormat.MonthNames; names[4] = "DifferentMay"; culture.DateTimeFormat.MonthNames = names;
            CultureInfo.CurrentCulture = culture;
            Assert.Null(DateExcelFormatResolver.ExcelFormat("MMMM", new DateTime(2024, 5, 20)));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.Null(DateExcelFormatResolver.ExcelFormat("d", new DateTime(2024, 5, 20)));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Null(DateExcelFormatResolver.ExcelFormat("dddd", new DateTime(1900, 1, 1)));
            Assert.NotNull(DateExcelFormatResolver.ExcelFormat("yyyy-MM-dd", new DateTime(1900, 1, 1)));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}
