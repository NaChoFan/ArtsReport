using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>从原生ODS数据样式验证Excel日期/钟表/累计时长代码，原值和显示文字不得由格式转换重算。</summary>
public sealed class OdsDateTimeFormatTests
{
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    /// <summary>日期字段按数量映射，并明确公历；m在日期中表示月，不能统一替换成分钟。</summary>
    /// <param name="format">Excel格式码。</param>
    /// <param name="yearStyle">原生年长短。</param>
    /// <param name="monthStyle">原生月长短。</param>
    /// <param name="textual">月份是否文字形式。</param>
    /// <param name="dayField">日或星期元素名。</param>
    /// <param name="dayStyle">日字段长短。</param>
    [Theory]
    [InlineData("yyyy-mm-dd", "long", "long", "false", "day", "long")]
    [InlineData("yy-m-d", "short", "short", "false", "day", "short")]
    [InlineData("yyyy mmm ddd", "long", "short", "true", "day-of-week", "short")]
    [InlineData("yyyy mmmm dddd", "long", "long", "true", "day-of-week", "long")]
    public async Task DateFieldsBecomeNativeOdfFields(string format, string yearStyle, string monthStyle, string textual, string dayField, string dayStyle)
    {
        XDocument content = await ExportAsync(format); XElement style = DataStyle(content);
        Assert.Equal(Number + "date-style", style.Name);
        Assert.Equal(yearStyle, style.Element(Number + "year")?.Attribute(Number + "style")?.Value);
        Assert.Equal(monthStyle, style.Element(Number + "month")?.Attribute(Number + "style")?.Value);
        Assert.Equal(textual, style.Element(Number + "month")?.Attribute(Number + "textual")?.Value);
        Assert.Equal(dayStyle, style.Element(Number + dayField)?.Attribute(Number + "style")?.Value);
        Assert.All(style.Elements().Where(e => e.Name != Number + "text"), e => Assert.Equal("gregorian", e.Attribute(Number + "calendar")?.Value));
        XElement cell = TypedCell(content); Assert.Equal("2026-11-28T13:14:15.12", cell.Attribute(Office + "date-value")?.Value);
        Assert.Contains("已准备日期", cell.Value);
    }

    /// <summary>月/分钟由Excel字段上下文判断；小时后及秒前的m为分钟，与相邻字面量无关。</summary>
    [Fact]
    public async Task MonthAndMinuteRemainDistinctInCombinedDateTime()
    {
        XElement style = DataStyle(await ExportAsync("yyyy\"年\"mm\"月\"dd\"日\" hh\"时\"mm\"分\"ss\"秒\""));
        Assert.Single(style.Elements(Number + "month")); Assert.Single(style.Elements(Number + "minutes"));
        Assert.Equal(new[] { "year", "text", "month", "text", "day", "text", "hours", "text", "minutes", "text", "seconds", "text" }, style.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("日 ", style.Elements(Number + "text").ElementAt(2).Value);
    }

    /// <summary>原生TimeSpan值不经天数浮点往返；累计字段扩展范围，普通时钟字段保持取模行为。</summary>
    /// <param name="format">钟表或累计格式。</param>
    /// <param name="truncate">是否截断最高字段的溢出。</param>
    /// <param name="topField">最高时间字段。</param>
    /// <param name="decimals">秒小数位。</param>
    [Theory]
    [InlineData("hh:mm:ss", "true", "hours", 0)] [InlineData("mm:ss", "true", "minutes", 0)]
    [InlineData("[h]:mm:ss", "false", "hours", 0)] [InlineData("[mm]:ss", "false", "minutes", 0)]
    [InlineData("[ss].000", "false", "seconds", 3)] [InlineData("hh:mm:ss.00", "true", "hours", 2)]
    public async Task ClockAndElapsedFieldsRetainNativeDuration(string format, string truncate, string topField, int decimals)
    {
        TimeSpan duration = TimeSpan.FromDays(2) + new TimeSpan(1, 2, 3) + TimeSpan.FromMilliseconds(120);
        XDocument content = await ExportAsync(format, new() { Text = "49:02:03.120", TimeSpanValue = duration });
        XElement style = DataStyle(content); Assert.Equal(Number + "time-style", style.Name);
        Assert.Equal(truncate, style.Attribute(Number + "truncate-on-overflow")?.Value); Assert.NotNull(style.Element(Number + topField));
        Assert.Equal(decimals == 0 ? null : decimals.ToString(CultureInfo.InvariantCulture), style.Element(Number + "seconds")?.Attribute(Number + "decimal-places")?.Value);
        Assert.Equal("P2DT1H2M3.12S", TypedCell(content).Attribute(Office + "time-value")?.Value);
        Assert.Contains("49:02:03.120", TypedCell(content).Value);
    }

    /// <summary>Excel区域前缀和AM/PM转为固定原生字段，不把其他字母子串当日期。</summary>
    [Fact]
    public async Task LocaleAndAmPmAreNativeAndQuotedCharactersStayLiteral()
    {
        XElement style = DataStyle(await ExportAsync("[$-409]h:mm AM/PM \"year m/d & < >\""));
        Assert.Equal("en-US", OdsPackageTestReader.CultureName(style));
        Assert.Equal("en", style.Attribute(Number + "language")?.Value); Assert.Equal("US", style.Attribute(Number + "country")?.Value);
        Assert.Single(style.Elements(Number + "am-pm")); Assert.Empty(style.Elements(Number + "month"));
        Assert.Equal(" year m/d & < >", style.Elements(Number + "text").Last().Value);
        Assert.Equal("fixed", style.Attribute(Number + "format-source")?.Value);
    }

    /// <summary>单独设计符也是有效钟表格式，不要求原格式中必须有小时字段。</summary>
    [Fact]
    public async Task StandaloneAmPmKeepsNativeTimeStyle()
    {
        XElement style = DataStyle(await ExportAsync("[$-409]AM/PM", new() { Text = "PM", TimeSpanValue = TimeSpan.FromHours(13) }));
        Assert.Equal(Number + "time-style", style.Name); Assert.Single(style.Elements(Number + "am-pm")); Assert.Empty(style.Elements(Number + "hours"));
    }

    /// <summary>ODF时间样式的小时/分钟/秒/设计符各最多一个，不能仅凭RNG可解析就接受不符合正文的重复字段。</summary>
    /// <param name="format">重复的时间字段。</param>
    [Theory]
    [InlineData("hh hh")] [InlineData("hh:mm:ss ss")] [InlineData("hh:mm AM/PM AM/PM")]
    public async Task RepeatedTimeFieldsAreRejected(string format) => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(format));

    /// <summary>原生表格格和独立文字共用数据样式去重，合法转义不增加相邻text元素。</summary>
    [Fact]
    public async Task TableCellsAndTextShareTheSameDeduplicatedStyle()
    {
        const string format = "[$-407]yyyy\\-mm\\-dd";
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 40, 8), FormatString = format, Content = new TextLayoutContent { Text = "日期", DateTimeValue = new(2026, 11, 28) } },
            new() { Bounds = new(0, 8, 40, 8), Content = new TableLayoutContent { Rows = [new() { Height = 8, Cells = [new() { FormatString = format, Text = "日期", DateTimeValue = new(2026, 11, 28) }] }] } }
        ] }] }] };
        XDocument content = await ExportLayoutAsync(layout); Assert.Single(content.Descendants(Number + "date-style"));
        Assert.Equal("de-DE", OdsPackageTestReader.CultureName(content.Descendants(Number + "date-style").Single()));
        Assert.Equal(2, content.Descendants(Table + "table-cell").Count(e => e.Attribute(Office + "value-type")?.Value == "date"));
        var dataNames = content.Descendants(Style + "style").Attributes(Style + "data-style-name").Select(a => a.Value).Distinct(); Assert.Single(dataNames);
    }

    /// <summary>不等价或未实现的格式仍明确拒绝；不能把畸形码改写成成功输出。</summary>
    /// <param name="format">未知或畸形格式。</param>
    [Theory]
    [InlineData("yyyyy-mm-dd")] [InlineData("yyyy-mm-dd\"")] [InlineData("hh:mm A/P")]
    [InlineData("[h]:mm:ss AM/PM")] [InlineData("[h]:[mm]:ss")] [InlineData("yyyy-mm-dd [h]")]
    [InlineData("[$-FFFFFF]yyyy-mm-dd")] [InlineData("ss.0000")] [InlineData("hh:mm:ss.##")]
    public async Task UnsupportedOrMalformedCodeStillFails(string format)
    {
        await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(format));
    }

    /// <summary>正式准备/导出入口消费上游生成的Excel区域格式；源对象/快照保留且实际文件可回读。</summary>
    [Fact]
    public async Task FormalPrepareGeneratedDateFormatReachesNativeFile()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"name":"ODS日期","parameters":[{"name":"Day"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","name":"Date","width":50,"height":10,"expression":"[Parameters.Day]","valueFormat":{"kind":"Date","format":"yyyy-MM-dd"}}]}]}]}
            """, "test.json");
        report.SetParameter("Day", new DateTime(2026, 11, 28));
        await report.PrepareAsync(); var snapshot = report.PreparedPages;
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-date-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            await report.ExportAsync(RenderFormat.Ods, path);
            XDocument content = OdsPackageTestReader.Read(await File.ReadAllBytesAsync(path));
            Assert.Single(content.Descendants(Number + "date-style")); Assert.Same(snapshot, report.PreparedPages);
        }
        finally { File.Delete(path); }
    }

    /// <summary>构造已准备日期/时长，格式只改变原生样式而不格式化数据。</summary>
    private static Task<XDocument> ExportAsync(string format, TextLayoutContent? value = null) => ExportLayoutAsync(new() { Pages = [new() { Bands = [new() { Components = [new()
    { Bounds = new(0, 0, 60, 8), FormatString = format, Content = value ?? new TextLayoutContent { Text = "已准备日期", DateTimeValue = new DateTime(2026, 11, 28, 13, 14, 15).AddMilliseconds(120) } }] }] }] });

    /// <summary>从正式导出器回读实际ZIP内原生数据样式。</summary>
    private static async Task<XDocument> ExportLayoutAsync(ReportLayoutDocument layout)
    {
        byte[] bytes = (await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content;
        return OdsPackageTestReader.Read(bytes);
    }

    /// <summary>通过实际单元格的样式引用找到对应数据样式，避免只断言未使用的孤立声明。</summary>
    private static XElement DataStyle(XDocument content)
    {
        string cellStyle = TypedCell(content).Attribute(Table + "style-name")!.Value;
        string dataStyle = content.Descendants(Style + "style").Single(e => e.Attribute(Style + "name")?.Value == cellStyle).Attribute(Style + "data-style-name")!.Value;
        return content.Descendants().Single(e => e.Attribute(Style + "name")?.Value == dataStyle);
    }

    /// <summary>获取带真实类型原值的单元格。</summary>
    private static XElement TypedCell(XDocument content) => content.Descendants(Table + "table-cell").Single(e => e.Attribute(Office + "value-type") is not null);
}
