using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>纯表达式日期原值与明确文本类型贯穿布局、模板往返、XLSX包及重复值清除。</summary>
public sealed class XlsxTypedExpressionValueTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>普通文本/单元格三格式后保存真实日期和自动Excel码，表达式只求值一次。</summary>
    [Theory]
    [InlineData(false, TemplateFormat.Json)] [InlineData(false, TemplateFormat.Xml)] [InlineData(false, TemplateFormat.Frx)]
    [InlineData(true, TemplateFormat.Json)] [InlineData(true, TemplateFormat.Xml)] [InlineData(true, TemplateFormat.Frx)]
    public async Task DateRemainsEditableAfterRoundTrip(bool table, TemplateFormat template)
    {
        var source = Model(table, new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" });
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Height = 10, Components = [source] }] }] };
        IReportTemplateSerializer serializer = template switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var date = new DateTime(2024, 5, 20, 13, 14, 15); int calls = 0;
        var component = new ReportComponentLayoutFactory().Create(report.Pages[0].Bands[0].Components[0], 0, new() { EvaluateExpression = (_, _) => { calls++; return date; } });
        var content = Content(component); Assert.Equal(1, calls); Assert.Equal(date, content.Date); Assert.False(content.PreserveText);
        Assert.Equal("2024-05-20", content.Text); Assert.Contains("yyyy", content.Format); Assert.Contains("mm", content.Format);
        var output = await Export(component); AssertNumericDate(output, date.ToOADate());
        var sheetCell = Read(output, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").Single(item => item.Element(Ns + "v") is not null);
        var styles = Read(output, "xl/styles.xml");
        int styleIndex = int.Parse((string)sheetCell.Attribute("s")!, CultureInfo.InvariantCulture);
        string formatId = (string)styles.Root!.Element(Ns + "cellXfs")!.Elements(Ns + "xf").ElementAt(styleIndex).Attribute("numFmtId")!;
        Assert.Contains(styles.Descendants(Ns + "numFmt"), item => (string?)item.Attribute("numFmtId") == formatId && ((string?)item.Attribute("formatCode"))?.Contains("yyyy", StringComparison.Ordinal) == true);
    }

    /// <summary>独立已知锚点验证Excel1900序列，不能直接对早期日期使用OLE Automation序列。</summary>
    [Theory]
    [InlineData(1900, 1, 1, 1)] [InlineData(1900, 2, 28, 59)] [InlineData(1900, 3, 1, 61)] [InlineData(1970, 1, 1, 25569)]
    public async Task DateSerialUsesExplicit1900System(int year, int month, int day, double expected)
    {
        var date = new DateTime(year, month, day);
        var component = Create(Model(false, new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" }), date);
        var output = await Export(component); AssertNumericDate(output, expected);
        Assert.Equal("0", (string?)Read(output, "xl/workbook.xml").Root!.Element(Ns + "workbookPr")!.Attribute("date1904"));
    }

    /// <summary>显式Excel码优先于自动转换，但不是从显示字符串再解析日期；原始时间部分仍保留。</summary>
    [Fact]
    public async Task ExplicitExcelCodeKeepsOriginalClockTime()
    {
        var source = Assert.IsType<TextObject>(Model(false, new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" }));
        source.FormatString = "yyyy-mm-dd hh:mm:ss";
        DateTime date = new(2024, 2, 29, 13, 14, 15);
        var component = Create(source, date); Assert.Equal(source.FormatString, component.FormatString);
        AssertNumericDate(await Export(component), date.ToOADate());
    }

    /// <summary>真实字符串不因纯表达式或用户启用公式而变成Excel数字/布尔/公式；静态模板仍保留旧推断策略。</summary>
    [Theory]
    [InlineData(false, "123")] [InlineData(false, "False")] [InlineData(false, "=2+2")]
    [InlineData(true, "123")] [InlineData(true, "False")] [InlineData(true, "=2+2")]
    public async Task ActualStringIsNotGuessed(bool table, string value)
    {
        var component = Create(Model(table, null), value); Assert.True(Content(component).PreserveText);
        AssertInlineText(await Export(component, true), value);
    }

    /// <summary>原生自定义数值无等价Excel码时保留显示文本，不保存舍入后的伪原值。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CustomNumericDisplayFallsBackToText(bool table)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var component = Create(Model(table, new() { Format = "0.00" }), 0.125m);
            Assert.True(Content(component).PreserveText); AssertInlineText(await Export(component), "0.13");
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>无法表达的时区和历史日期保留显示文本及布局原日期，禁止猜数或生成无效负日期。</summary>
    [Theory]
    [InlineData("offset")] [InlineData("historic")] [InlineData("precision")]
    public async Task NonEquivalentDatesRemainText(string feature)
    {
        object date = feature == "offset" ? new DateTimeOffset(2024, 5, 20, 13, 14, 15, TimeSpan.FromHours(8))
            : feature == "historic" ? new DateTime(1899, 12, 31) : new DateTime(2024, 5, 20, 13, 14, 15).AddTicks(1239000);
        string format = feature == "offset" ? "o" : feature == "precision" ? "HH:mm:ss.fff" : "yyyy-MM-dd";
        var component = Create(Model(false, new() { Kind = ReportValueFormatKind.Date, Format = format }), date);
        var content = Content(component); Assert.True(content.PreserveText); Assert.NotNull(content.Date);
        AssertInlineText(await Export(component), string.Format(CultureInfo.CurrentCulture, "{0:" + format + "}", date));
    }

    /// <summary>数字/日期重复清除同时删除原始元数据，空白重复位置不能导出隐藏业务值。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DuplicateClearRemovesRawValue(bool date)
    {
        var source = Assert.IsType<TextObject>(Model(false, date ? new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" } : null));
        source.Name = "Value"; source.Duplicates = TextDuplicateMode.Clear;
        if (!date) source.NumberFormat = new() { UseLocale = false, DecimalDigits = 2 };
        object value = date ? new DateTime(2024, 5, 20) : 3.14m;
        var first = Create(source, value); var second = Create(source, value); second.Bounds = second.Bounds with { Top = 10 };
        ReportLayoutPage page = new() { Width = 100, Height = 50 }; ReportBand band = new() { Name = "Rows", Components = [source] };
        LayoutBand a = new() { Components = [first] }; LayoutBand b = new() { Components = [second] };
        DuplicateTextLayoutProcessor processor = new(); processor.Process(page, band, a, new object()); processor.Process(page, band, b, new object());
        var content = Assert.IsType<TextLayoutContent>(second.Content); Assert.Empty(content.Text); Assert.Null(content.NumericValue); Assert.Null(content.DateTimeValue); Assert.True(content.PreserveText);
        page.Bands = [a, b]; var layout = new ReportLayoutDocument { Pages = [page] };
        byte[] output = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content;
        XlsxSchemaValidationTests.AssertValid(output); Assert.Single(Read(output, "xl/worksheets/sheet1.xml").Descendants(Ns + "v"));
    }

    /// <summary>日期只登记在纯值上；混合文字即使恰好成为数字/公式也保留文本类型。</summary>
    [Fact]
    public async Task MixedExpressionTextNeverInventsRawValue()
    {
        TextObject source = new() { Width = 80, Height = 10, Text = "=2+[Rows.V]", ValueFormat = new() { Format = "G" } };
        var component = Create(source, "2"); var content = Content(component);
        Assert.Null(content.Date); Assert.True(content.PreserveText); AssertInlineText(await Export(component, true), "=2+2");
    }

    /// <summary>单日类型默认按短日期显示并保留零时刻；不能使用DateTime的默认G强行格式化DateOnly。</summary>
    [Fact]
    public async Task DateOnlyUsesActualDefaultDisplay()
    {
        DateOnly date = new(2024, 5, 20); var component = Create(Model(false, null), date);
        Assert.Equal(date.ToString(CultureInfo.CurrentCulture), Content(component).Text);
        Assert.Equal(date.ToDateTime(TimeOnly.MinValue), Content(component).Date);
        AssertNumericDate(await Export(component), date.ToDateTime(TimeOnly.MinValue).ToOADate());
    }

    /// <summary>横向正文合并片段只在原锚点保留原值，清空片段必须保持文本类型边界。</summary>
    [Fact]
    public void HorizontalSlicesKeepDateOnlyAtOriginalAnchor()
    {
        DateTime date = new(2024, 5, 20);
        TableLayoutCell cell = new() { Text = "2024-05-20", DateTimeValue = date, FormatString = "yyyy-mm-dd", ColumnSpan = 2, RowSpan = 1 };
        TableLayoutContent table = new() { HeaderColumnCount = 0, HeaderRowCount = 0, ColumnWidths = [20, 20], Rows = [new() { Height = 10, Cells = [cell] }] };
        var panels = MatrixHorizontalPaginator.Split(table, 40, 20, default); Assert.Equal(2, panels.Count);
        Assert.Equal(date, panels[0].Rows[0].Cells[0].DateTimeValue);
        Assert.Null(panels[1].Rows[0].Cells[0].DateTimeValue); Assert.True(panels[1].Rows[0].Cells[0].PreserveText); Assert.Empty(panels[1].Rows[0].Cells[0].Text);
    }

    /// <summary>分页文字片段不重复整体原值且不猜数/公式，保留当前片段的显示文字。</summary>
    [Fact]
    public void TextFragmentsDoNotRepeatWholeRawValue()
    {
        var content = new TextLayoutContent { Text = "123\n=2+2", NumericValue = 123, DateTimeValue = new DateTime(2024, 5, 20), TimeSpanValue = TimeSpan.FromDays(2), WordWrap = false };
        var source = new LayoutComponent { Bounds = new(0, 0, 80, 30), FontSize = 10, Content = content };
        var method = typeof(ReportLayoutEngine).GetMethod("CreateTextBreakComponent", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var fragment = Assert.IsType<LayoutComponent>(method.Invoke(null, [source, content, 0d, 0d, 0d, 30d]));
        var result = Assert.IsType<TextLayoutContent>(fragment.Content);
        Assert.Null(result.NumericValue); Assert.Null(result.DateTimeValue); Assert.Null(result.TimeSpanValue); Assert.True(result.PreserveText);
    }

    /// <summary>直接日期布局缺少样式时保留文本，最大日期序列舍入越界也不写成10000年的非法日期。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MissingDateStyleAndRangeOverflowRemainText(bool maximum)
    {
        var component = maximum ? Create(Model(false, new() { Format = "yyyy-MM-dd" }), DateTime.MaxValue)
            : new LayoutComponent { Bounds = new(0, 0, 80, 10), Content = new TextLayoutContent { Text = "2024-05-20", DateTimeValue = new DateTime(2024, 5, 20) } };
        AssertInlineText(await Export(component), maximum ? "9999-12-31" : "2024-05-20");
    }

    /// <summary>分格字清除同时清空每格，保留格阵边界；数字字符是字符而不是另一个业务数字。</summary>
    [Fact]
    public async Task CellularClearAndCharacterTypesAreLiteral()
    {
        CellularTextObject source = new() { Name = "Value", Width = 80, Height = 10, CellWidth = 5, CellHeight = 10, Expression = "[Rows.V]", Duplicates = TextDuplicateMode.Clear };
        var first = Create(source, "12"); var second = Create(source, "12");
        ReportLayoutPage page = new(); ReportBand band = new() { Name = "Rows", Components = [source] };
        var processor = new DuplicateTextLayoutProcessor();
        processor.Process(page, band, new() { Components = [first] }, new object());
        processor.Process(page, band, new() { Components = [second] }, new object());
        var content = Assert.IsType<TextLayoutContent>(second.Content); Assert.NotEmpty(content.Cells); Assert.All(content.Cells, cell => Assert.Empty(cell.Text));
        var sheet = Read(await Export(first, true), "xl/worksheets/sheet1.xml");
        Assert.Empty(sheet.Descendants(Ns + "v")); Assert.Contains(sheet.Descendants(Ns + "c"), cell => (string?)cell.Attribute("t") == "inlineStr" && cell.Element(Ns + "is")?.Value == "1");
    }

    /// <summary>根显示配置覆盖角色数字格式后，不能沿用被覆盖策略的自动Excel码伪装等价。</summary>
    [Fact]
    public async Task MatrixRootDisplayFallsBackWithoutIncorrectNativeCode()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            MatrixObject source = new() { Width = 80, Height = 20, DataSourceName = "Rows", RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", ValueFormat = "0.00", ShowRowTotals = false, ShowColumnTotals = false,
                Appearance = new() { Detail = new() { Detail = new() { NumberFormat = new() { Currency = true, UseLocale = false, DecimalDigits = 2 } } } } };
            ReportExecutionContext context = new(); context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["R"] = "A", ["C"] = "X", ["V"] = 0.125m })]));
            var evaluator = new ArtsReport.Scripting.BasicReportExpressionEvaluator();
            var component = new ReportComponentLayoutFactory().Create(source, 0, new() { ExecutionContext = context, EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }) });
            var table = Assert.IsType<TableLayoutContent>(component.Content);
            var value = Assert.Single(table.Rows.SelectMany(row => row.Cells).Where(cell => cell.MatrixAggregateValue is not null));
            Assert.True(value.PreserveText); Assert.Null(value.NumericValue); Assert.Null(value.FormatString); Assert.Equal("0.13", value.Text);
            AssertInlineText(await Export(component), "0.13");
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>DateOnly空格式保持短日期，而DateTimeOffset缺省/空格式保留偏移文字，不误用DateTime默认G。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OffsetDefaultAndEmptyDateOnlyHaveDifferentDefaults(bool empty)
    {
        var display = empty ? new ReportValueFormat { Format = string.Empty } : null;
        DateOnly date = new(2024, 5, 20);
        var day = Create(Model(false, display), date); AssertNumericDate(await Export(day), date.ToDateTime(TimeOnly.MinValue).ToOADate());
        DateTimeOffset offset = new(2024, 5, 20, 13, 14, 15, TimeSpan.FromHours(8));
        var component = Create(Model(false, display), offset); Assert.True(Content(component).PreserveText);
        string expected = empty ? string.Format(CultureInfo.CurrentCulture, "{0:}", offset) : Convert.ToString(offset, CultureInfo.CurrentCulture)!;
        AssertInlineText(await Export(component), expected);
    }

    private static ReportComponent Model(bool table, ReportValueFormat? format)
        => table ? new TableObject { Width = 80, Height = 10, Rows = [new() { Height = 10, Cells = [new() { Expression = "[Rows.V]", ValueFormat = format }] }] }
            : new TextObject { Width = 80, Height = 10, Expression = "[Rows.V]", ValueFormat = format };
    private static LayoutComponent Create(ReportComponent source, object? value)
        => new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => value });
    private static (string Text, DateTime? Date, string? Format, bool PreserveText) Content(LayoutComponent component)
        => component.Content is TextLayoutContent text ? (text.Text, text.DateTimeValue, component.FormatString, text.PreserveText)
            : Cell(Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Cells[0]);
    private static (string Text, DateTime? Date, string? Format, bool PreserveText) Cell(TableLayoutCell cell)
        => (cell.Text, cell.DateTimeValue, cell.FormatString, cell.PreserveText);
    private static async Task<byte[]> Export(LayoutComponent component, bool formulas = false)
    {
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 100, Height = 50, Bands = [new() { Components = [component] }] }] };
        byte[] output = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, FormatOptions = new XlsxExportOptions { AllowFormulas = formulas } })).Content;
        XlsxSchemaValidationTests.AssertValid(output); return output;
    }
    private static void AssertNumericDate(byte[] output, double expected)
    {
        var value = Assert.Single(Read(output, "xl/worksheets/sheet1.xml").Descendants(Ns + "v"));
        Assert.Equal(expected, double.Parse(value.Value, CultureInfo.InvariantCulture), 8); Assert.Null(value.Parent!.Attribute("t"));
    }
    private static void AssertInlineText(byte[] output, string expected)
    {
        var cell = Assert.Single(Read(output, "xl/worksheets/sheet1.xml").Descendants(Ns + "c").Where(item => item.Element(Ns + "is")?.Value == expected));
        Assert.Equal("inlineStr", (string?)cell.Attribute("t")); Assert.Null(cell.Element(Ns + "v")); Assert.Null(cell.Element(Ns + "f"));
    }
    private static XDocument Read(byte[] output, string path)
    {
        using ZipArchive zip = new(new MemoryStream(output), ZipArchiveMode.Read); using var input = zip.GetEntry(path)!.Open(); return XDocument.Load(input);
    }
}
