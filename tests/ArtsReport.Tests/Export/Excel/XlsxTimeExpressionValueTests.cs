using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>钟表时间/完整时长原值、三格式及XLSX实际样式绑定回归。</summary>
public sealed class XlsxTimeExpressionValueTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    /// <summary>两入口×两实际时间类型×三模板格式。</summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (bool table in new[] { false, true })
            foreach (bool duration in new[] { false, true })
                foreach (TemplateFormat format in new[] { TemplateFormat.Json, TemplateFormat.Xml, TemplateFormat.Frx }) yield return [table, duration, format];
    }

    /// <summary>TimeOnly保存日内比例，TimeSpan显式elapsed格式保存完整多日值；一次求值和模板往返。</summary>
    [Theory, MemberData(nameof(Cases))]
    public async Task TimeAndElapsedDurationRoundTrip(bool table, bool duration, TemplateFormat format)
    {
        ReportValueFormat display = new() { Kind = duration ? ReportValueFormatKind.Custom : ReportValueFormatKind.Time, Format = duration ? @"d\.hh\:mm\:ss" : "HH:mm:ss" };
        var source = Model(table, display, duration ? "[h]:mm:ss" : null);
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Height = 10, Components = [source] }] }] };
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        object value = duration ? new TimeSpan(2, 3, 4, 5) : new TimeOnly(13, 14, 15); int calls = 0;
        var component = new ReportComponentLayoutFactory().Create(report.Pages[0].Bands[0].Components[0], 0, new() { EvaluateExpression = (_, _) => { calls++; return value; } });
        var content = Content(component); TimeSpan original = duration ? (TimeSpan)value : ((TimeOnly)value).ToTimeSpan();
        Assert.Equal(1, calls); Assert.Equal(original, content.Time); Assert.False(content.PreserveText);
        Assert.Equal(duration ? "2.03:04:05" : "13:14:15", content.Text); Assert.Null(content.Date);
        if (duration) Assert.Equal("[h]:mm:ss", content.Format); else Assert.Contains("hh", content.Format);
        var output = await Export(component); AssertRawTime(output, original.TotalDays, duration ? "[h]" : "hh");
    }

    /// <summary>无显示配置TimeSpan默认c，与TimeOnly默认短时间分离；不会凭显示字符猜数。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task DefaultActualTypesHaveDifferentFormats(bool table, bool only)
    {
        object value = only ? new TimeOnly(13, 14, 0) : new TimeSpan(13, 14, 0);
        var component = Create(Model(table, null), value); var content = Content(component);
        Assert.Equal(Convert.ToString(value, CultureInfo.CurrentCulture), content.Text); Assert.NotNull(content.Time); Assert.False(content.PreserveText);
        AssertRawTime(await Export(component), new TimeSpan(13, 14, 0).TotalDays, only ? "h" : "hh");
    }

    /// <summary>长时长的h/hh只显示小时分量，但结构化值仍保留天数；原生Custom小于一天的12小时转换不能假装24小时。</summary>
    [Fact]
    public async Task NativeCoercionAndDurationHourComponentStayDistinct()
    {
        var source = Model(false, new() { Format = @"hh\:mm\:ss" });
        var longSpan = new TimeSpan(2, 13, 14, 15);
        var longValue = Create(source, longSpan); Assert.False(Content(longValue).PreserveText);
        Assert.Equal("13:14:15", Content(longValue).Text); AssertRawTime(await Export(longValue), longSpan.TotalDays, "hh");
        var shortSpan = new TimeSpan(13, 14, 15); var shortValue = Create(source, shortSpan);
        Assert.True(Content(shortValue).PreserveText); Assert.Equal("01:14:15", Content(shortValue).Text);
        AssertText(await Export(shortValue), "01:14:15");
    }

    /// <summary>负时间、默认多日c、精度不等价、包含日期的原生时间转换及极大值保持显示文本和完整原值。</summary>
    [Theory]
    [InlineData("negative")] [InlineData("days")] [InlineData("ticks")] [InlineData("date")] [InlineData("maximum")]
    public async Task NonEquivalentTimeKeepsTextAndTicks(string feature)
    {
        TimeSpan value = feature switch { "negative" => -new TimeSpan(1, 2, 3), "days" => new TimeSpan(2, 3, 4, 5), "ticks" => new TimeSpan(13, 14, 15).Add(TimeSpan.FromTicks(1239000)), "maximum" => TimeSpan.MaxValue, _ => new TimeSpan(13, 14, 15) };
        ReportValueFormat? display = feature == "ticks" ? new() { Kind = ReportValueFormatKind.Time, Format = "HH:mm:ss.fff" }
            : feature == "date" ? new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" } : null;
        var component = Create(Model(false, display, feature is "negative" or "maximum" ? "[h]:mm:ss" : null), value);
        var content = Content(component); Assert.Equal(value, content.Time); Assert.True(content.PreserveText); Assert.Null(content.Date);
        AssertText(await Export(component), content.Text);
    }

    /// <summary>TimeOnly空格式依旧短时间，不被DateTime默认G变成日期；地区短时间顺序按快照展开。</summary>
    [Theory]
    [InlineData("en-US")] [InlineData("de-DE")] [InlineData("fr-FR")]
    public async Task ClockLocaleAndEmptyFormatUseActualType(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            TimeOnly value = new(13, 14, 0);
            var component = Create(Model(false, new() { Kind = ReportValueFormatKind.Time, Format = string.Empty }), value);
            Assert.Equal(value.ToString(CultureInfo.CurrentCulture), Content(component).Text); Assert.False(Content(component).PreserveText);
            AssertRawTime(await Export(component), value.ToTimeSpan().TotalDays, culture == "en-US" ? "h\":\"mm\" \"AM/PM" : "hh");
            Assert.Equal(culture, CultureInfo.CurrentCulture.Name);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>混合时间内容不登记单一原值；零时长不按数字零隐藏，指定原值隐藏后不遗留时间元数据。</summary>
    [Fact]
    public async Task MixedAndHiddenTimesHaveNoInventedRawValue()
    {
        TextObject source = new() { Width = 80, Height = 10, Text = "T:[Rows.V]", ValueFormat = new() { Kind = ReportValueFormatKind.Time, Format = "HH:mm:ss" } };
        var mixed = Create(source, new TimeOnly(13, 14, 15)); Assert.Null(Content(mixed).Time); Assert.True(Content(mixed).PreserveText); AssertText(await Export(mixed), "T:13:14:15");
        source.Text = ""; source.Expression = "[Rows.V]"; source.HideZeros = true;
        var zero = Create(source, TimeSpan.Zero); Assert.Equal(TimeSpan.Zero, Content(zero).Time); Assert.Equal("00:00:00", Content(zero).Text);
        source.HideValue = "00:00:00"; var hidden = Create(source, TimeSpan.Zero); Assert.Null(Content(hidden).Time); Assert.Empty(Content(hidden).Text);
    }

    /// <summary>时间重复清除、横向分片和文字分页不能复制或遗留完整时长。</summary>
    [Fact]
    public void ClearAndHorizontalSlicesMaintainTimeBoundary()
    {
        TextObject source = new() { Name = "Value", Width = 80, Height = 10, Expression = "[Rows.V]", Duplicates = TextDuplicateMode.Clear };
        var first = Create(source, new TimeSpan(13, 14, 0)); var second = Create(source, new TimeSpan(13, 14, 0));
        var processor = new DuplicateTextLayoutProcessor(); ReportLayoutPage page = new(); ReportBand band = new() { Name = "Rows", Components = [source] };
        processor.Process(page, band, new() { Components = [first] }, new object()); processor.Process(page, band, new() { Components = [second] }, new object());
        Assert.Null(Content(second).Time); Assert.True(Content(second).PreserveText); Assert.Empty(Content(second).Text);
        TableLayoutContent table = new() { HeaderColumnCount = 0, HeaderRowCount = 0, ColumnWidths = [20, 20], Rows = [new() { Height = 10, Cells = [new() { Text = "13:14:00", TimeSpanValue = new TimeSpan(13, 14, 0), ColumnSpan = 2, RowSpan = 1 }] }] };
        var panels = MatrixHorizontalPaginator.Split(table, 40, 20, default);
        Assert.Equal(new TimeSpan(13, 14, 0), panels[0].Rows[0].Cells[0].TimeSpanValue); Assert.Null(panels[1].Rows[0].Cells[0].TimeSpanValue); Assert.True(panels[1].Rows[0].Cells[0].PreserveText);
    }

    /// <summary>外部布局即使未标记文本回退，也不能凭无样式或越界时间生成非法原生格。</summary>
    [Theory]
    [InlineData("missing")] [InlineData("negative")] [InlineData("overflow")]
    public async Task ExternalTimeLayoutsKeepInvalidOrUnstyledValuesAsText(string feature)
    {
        var component = new LayoutComponent
        {
            Bounds = new(0, 0, 80, 10), FormatString = feature == "missing" ? null : "[h]:mm:ss",
            Content = new TextLayoutContent { Text = "duration", TimeSpanValue = feature switch { "negative" => TimeSpan.FromHours(-1), "overflow" => TimeSpan.MaxValue, _ => TimeSpan.FromDays(2) } },
        };
        AssertText(await Export(component), "duration");
    }

    /// <summary>自动钟表格式只在精度等价时生成；显式Excel码不改显示串或真实低位。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MillisecondClockKeepsRealFractionAndExplicitFormatPriority(bool explicitFormat)
    {
        TimeOnly value = new(13, 14, 15, 123);
        var component = Create(Model(true, new() { Kind = ReportValueFormatKind.Time, Format = "HH:mm:ss.fff" }, explicitFormat ? "hh:mm:ss.0000" : null), value);
        Assert.Equal("13:14:15.123", Content(component).Text); Assert.Equal(value.ToTimeSpan(), Content(component).Time); Assert.False(Content(component).PreserveText);
        AssertRawTime(await Export(component), value.ToTimeSpan().TotalDays, explicitFormat ? "ss.0000" : "ss.000");
    }

    private static ReportComponent Model(bool table, ReportValueFormat? format, string? excel = null)
        => table ? new TableObject { Width = 80, Height = 10, Rows = [new() { Height = 10, Cells = [new() { Expression = "[Rows.V]", ValueFormat = format, FormatString = excel }] }] }
            : new TextObject { Width = 80, Height = 10, Expression = "[Rows.V]", ValueFormat = format, FormatString = excel };
    private static LayoutComponent Create(ReportComponent source, object value) => new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => value });
    private static (string Text, TimeSpan? Time, DateTime? Date, string? Format, bool PreserveText) Content(LayoutComponent component)
        => component.Content is TextLayoutContent text ? (text.Text, text.TimeSpanValue, text.DateTimeValue, component.FormatString, text.PreserveText)
            : Cell(Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Cells[0]);
    private static (string Text, TimeSpan? Time, DateTime? Date, string? Format, bool PreserveText) Cell(TableLayoutCell cell) => (cell.Text, cell.TimeSpanValue, cell.DateTimeValue, cell.FormatString, cell.PreserveText);
    private static async Task<byte[]> Export(LayoutComponent component)
    {
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 100, Height = 50, Bands = [new() { Components = [component] }] }] };
        byte[] output = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content; XlsxSchemaValidationTests.AssertValid(output); return output;
    }
    private static void AssertRawTime(byte[] output, double expected, string code)
    {
        var cell = Assert.Single(Read(output, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").Where(item => item.Element(Ns + "v") is not null));
        Assert.Equal(expected, double.Parse(cell.Element(Ns + "v")!.Value, CultureInfo.InvariantCulture), 12); Assert.Null(cell.Attribute("t"));
        var styles = Read(output, "xl/styles.xml"); int index = int.Parse((string)cell.Attribute("s")!, CultureInfo.InvariantCulture);
        string id = (string)styles.Root!.Element(Ns + "cellXfs")!.Elements(Ns + "xf").ElementAt(index).Attribute("numFmtId")!;
        Assert.Contains(styles.Descendants(Ns + "numFmt"), item => (string?)item.Attribute("numFmtId") == id && ((string?)item.Attribute("formatCode"))?.Contains(code, StringComparison.Ordinal) == true);
    }
    private static void AssertText(byte[] output, string expected)
    {
        var cell = Assert.Single(Read(output, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").Where(item => item.Element(Ns + "is")?.Value == expected));
        Assert.Equal("inlineStr", (string?)cell.Attribute("t")); Assert.Null(cell.Element(Ns + "v")); Assert.Null(cell.Element(Ns + "f"));
    }
    private static XDocument Read(byte[] output, string path)
    {
        using ZipArchive zip = new(new MemoryStream(output), ZipArchiveMode.Read); using var input = zip.GetEntry(path)!.Open(); return XDocument.Load(input);
    }
}
