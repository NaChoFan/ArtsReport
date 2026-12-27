using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>数值日期不能只附加ODF日期样式，需处理Excel1900兼容日及ODF零日的不同含义。</summary>
public sealed class OdsNumericDateSerialTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>真实日期按Excel1900规则转成原生日期，不能让Calc把早期序号错解为前一天。</summary>
    /// <param name="serial">来自准备布局的Excel日期序号。</param>
    /// <param name="expected">与序号语义对应的真实日历值。</param>
    [Theory]
    [InlineData(1, "1900-01-01T00:00:00")] [InlineData(1.5, "1900-01-01T12:00:00")]
    [InlineData(59, "1900-02-28T00:00:00")] [InlineData(59.75, "1900-02-28T18:00:00")]
    [InlineData(61, "1900-03-01T00:00:00")] [InlineData(61.25, "1900-03-01T06:00:00")]
    [InlineData(45292, "2024-01-01T00:00:00")] [InlineData(2958465.5, "9999-12-31T12:00:00")]
    public async Task RealExcelDatesAreNativeOdfDates(double serial, string expected)
    {
        TextLayoutContent value = new() { Text = "保留准备显示", NumericValue = serial };
        XElement cell = Cell(await ExportAsync(Page(value, "yyyy-mm-dd hh:mm:ss")));
        Assert.Equal("date", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(expected, cell.Attribute(Office + "date-value")?.Value);
        Assert.Null(cell.Attribute(Office + "value")); Assert.Equal("保留准备显示", cell.Element(Text + "p")?.Value);
        Assert.Equal(serial, value.NumericValue); Assert.Null(value.DateTimeValue); Assert.False(value.PreserveText);
    }

    /// <summary>无日期的钟表/累计格式以天为数值单位，生成完整ODF时长，不能误用日历闰日偏移。</summary>
    /// <param name="serial">Excel时间以天为单位的数值。</param>
    /// <param name="expected">完整duration。</param>
    [Theory]
    [InlineData(0, "PT0S")] [InlineData(0.5, "PT12H")] [InlineData(2.125, "P2DT3H")]
    [InlineData(60.5, "P60DT12H")] [InlineData(-0.5, "-PT12H")] [InlineData(10000000, "P10000000D")]
    public async Task NumericClockAndElapsedValuesAreNativeDurations(double serial, string expected)
    {
        XElement cell = Cell(await ExportAsync(Page(new() { Text = "时长原文", NumericValue = serial }, "[h]:mm:ss")));
        Assert.Equal("time", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(expected, cell.Attribute(Office + "time-value")?.Value);
        Assert.Null(cell.Attribute(Office + "date-value")); Assert.Null(cell.Attribute(Office + "value"));
    }

    /// <summary>Excel的0日/虚构闰日、负日历与越界值不能换成另一天；沿用已有显示文字回退，不编造日历。</summary>
    /// <param name="serial">不能表示为真实Excel1900日历的数值。</param>
    [Theory]
    [InlineData(0)] [InlineData(0.5)] [InlineData(60)] [InlineData(60.75)] [InlineData(-1)] [InlineData(2958466)]
    public async Task NonRealCalendarDaysKeepPreparedDisplayAsText(double serial)
    {
        TextLayoutContent value = new() { Text = "Excel特殊日历显示", NumericValue = serial };
        XElement cell = Cell(await ExportAsync(Page(value, "yyyy-mm-dd")));
        Assert.Equal("string", cell.Attribute(Office + "value-type")?.Value); Assert.Equal("Excel特殊日历显示", cell.Element(Text + "p")?.Value);
        Assert.Null(cell.Attribute(Office + "date-value")); Assert.Null(cell.Attribute(Office + "value"));
        Assert.Equal(serial, value.NumericValue); Assert.False(value.PreserveText);
    }

    /// <summary>Excel1900早期星期与公历不同；早期组合显示保留准备文字，3月起可写真实日历。</summary>
    /// <param name="serial">早期或正常日期序号。</param>
    /// <param name="type">可等价输出的类型。</param>
    [Theory]
    [InlineData(1, "string")] [InlineData(61, "date")]
    public async Task EarlyWeekdayCodesDoNotPretendGregorianEquivalence(double serial, string type)
    {
        XElement cell = Cell(await ExportAsync(Page(new() { Text = "原Excel星期显示", NumericValue = serial }, "ddd yyyy-mm-dd")));
        Assert.Equal(type, cell.Attribute(Office + "value-type")?.Value);
        Assert.Equal("原Excel星期显示", cell.Element(Text + "p")?.Value);
    }

    /// <summary>超出CLR duration可表示范围时保留准备显示，不溢出、不回绕成另一段时长。</summary>
    [Fact]
    public async Task UnrepresentableDurationKeepsPreparedText()
    {
        XElement cell = Cell(await ExportAsync(Page(new() { Text = "超大时长原显示", NumericValue = int.MaxValue }, "[h]:mm:ss")));
        Assert.Equal("string", cell.Attribute(Office + "value-type")?.Value); Assert.Equal("超大时长原显示", cell.Element(Text + "p")?.Value);
    }

    /// <summary>没有时间语义的原生数字不变，PreserveText优先，数字文字也不由日期样式猜数。</summary>
    [Fact]
    public async Task OrdinaryNumbersPreservedTextAndNumericStringsDoNotChangeType()
    {
        XElement number = Cell(await ExportAsync(Page(new() { Text = "1.00", NumericValue = 1 }, "0.00")));
        Assert.Equal("float", number.Attribute(Office + "value-type")?.Value); Assert.Equal("1", number.Attribute(Office + "value")?.Value);
        XElement forced = Cell(await ExportAsync(Page(new() { Text = "001", NumericValue = 1, PreserveText = true }, "yyyy-mm-dd")));
        Assert.Equal("string", forced.Attribute(Office + "value-type")?.Value); Assert.Equal("001", forced.Element(Text + "p")?.Value);
        XElement text = Cell(await ExportAsync(Page(new() { Text = "61" }, "yyyy-mm-dd")));
        Assert.Equal("string", text.Attribute(Office + "value-type")?.Value); Assert.Null(text.Attribute(Office + "date-value"));
    }

    /// <summary>表格覆盖和统一格式目录选择日期/时长类型，不能只修独立文本路径。</summary>
    [Fact]
    public async Task TableCellFormatsDetermineCalendarOrDurationWithoutMutatingCells()
    {
        TableLayoutCell date = new() { Text = "1900年1月1日", NumericValue = 1, FormatString = "yyyy-mm-dd" },
            time = new() { Text = "12小时", NumericValue = 0.5, FormatString = "hh:mm" };
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [new()
        { Bounds = new(0, 0, 40, 8), Content = new TableLayoutContent { ColumnWidths = [20, 20], Rows = [new() { Height = 8, Cells = [date, time] }] } }] }] }] };
        XElement[] cells = (await ExportAsync(layout)).Descendants(Table + "table-cell").Where(e => e.Attribute(Office + "value-type") is not null).ToArray();
        Assert.Equal("1900-01-01T00:00:00", cells[0].Attribute(Office + "date-value")?.Value);
        Assert.Equal("PT12H", cells[1].Attribute(Office + "time-value")?.Value); Assert.Equal(1, date.NumericValue); Assert.Equal(0.5, time.NumericValue);
    }

    /// <summary>数值序号经过正式FPX准备文件和Report出口后仍按同一规则输出，源快照不被修改。</summary>
    [Fact]
    public async Task FormalPreparedFileUsesSameDateSerialRules()
    {
        ReportLayoutDocument layout = Page(new() { Text = "1900-01-01", NumericValue = 1 }, "[$-409]yyyy-mm-dd");
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, layout, "序号合成");
        prepared.Position = 0; using Report report = new(); await report.LoadPreparedAsync(prepared); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output);
        Assert.Equal("1900-01-01T00:00:00", Cell(Read(output.ToArray())).Attribute(Office + "date-value")?.Value); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>构造仅含一个数值/文本的合成准备页。</summary>
    private static ReportLayoutDocument Page(TextLayoutContent value, string format) => new() { Pages = [new() { Width = 80, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), SourceName = "SyntheticSerial", Bounds = new(0, 0, 60, 8), Content = value, FormatString = format }] }] }] };

    /// <summary>回读实际ODS内容部件，不解析显示文字。</summary>
    private static async Task<XDocument> ExportAsync(ReportLayoutDocument layout) => Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);

    /// <summary>只读打开本次内存ZIP并加载原生XML。</summary>
    private static XDocument Read(byte[] bytes)
    {
        return OdsPackageTestReader.Read(bytes);
    }

    /// <summary>取得携带业务值的锚点，不把空白网格误计为数据。</summary>
    private static XElement Cell(XDocument content) => content.Descendants(Table + "table-cell").Single(e => e.Attribute(Office + "value-type") is not null);
}
