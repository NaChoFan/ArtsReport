using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证交叉表显示格式与Excel原始数值分离，百分比、货币和四舍五入不改变结构化汇总。</summary>
public sealed class MatrixValueFormatTests
{
    /// <summary>同一个金额格内先按十进制求和，再按货币规则显示到分。显示舍入不得污染结构化原值。</summary>
    /// <param name="expression">直接字段或含十进制转换的乘积。</param>
    /// <returns>验证原生金额格的文字与数值元数据。</returns>
    [Theory]
    [InlineData("[Rows.Price]")]
    [InlineData("[Rows.Price] * [Rows.Units] * (decimal)(1 - [Rows.Discount])")]
    public async Task DecimalCurrencySumDoesNotLoseHalfACent(string expression)
    {
        string xml = $$"""
            <Report><ReportPage Name="P"><ReportTitleBand Name="B" Height="80">
              <MatrixObject Name="Amounts" Width="240" Height="60" DataSource="Rows" AutoSize="false">
                <MatrixRows><Header Expression="[Rows.Region]" Totals="false"/></MatrixRows>
                <MatrixColumns><Header Expression="[Rows.Month]" Totals="false"/></MatrixColumns>
                <MatrixCells><Cell Expression="{{expression}}"/></MatrixCells>
                <TableColumn Width="120"/><TableColumn Width="120"/>
                <TableRow Height="30"><TableCell Text="Sales"/><TableCell Text="[Month]" AllowExpressions="false"/></TableRow>
                <TableRow Height="30"><TableCell Text="[Region]" AllowExpressions="false"/>
                  <TableCell Text="Amount" AllowExpressions="false" Format="Currency" Format.UseLocale="true" Format.DecimalDigits="2"/>
                </TableRow>
              </MatrixObject>
            </ReportTitleBand></ReportPage></Report>
            """;
        using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", new[] { 1.005m, 1m }.Select(price => new ReportDataRow(new Dictionary<string, object?>
        {
            ["Region"] = "West", ["Month"] = "June", ["Price"] = price, ["Units"] = 1, ["Discount"] = 0m,
        }))));
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (code, runtime) => evaluator.Evaluate(code, new() { ExecutionContext = runtime }),
        });
        var amount = Table(layout).Rows[1].Cells[1];
        Assert.Equal(2.005m.ToString("C2", CultureInfo.CurrentCulture), amount.Text);
        Assert.Equal(2.005, amount.MatrixAggregateValue!.Value, 12);
    }

    /// <summary>三种模板往返后，百分比显示及Excel原始值和格式继续贯通，不把12.5%当成12.5。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task PercentFormatsRoundTripAndKeepRawExcelValues(TemplateFormat format)
    {
        var report = CreateReport("0.0%", "0.0%");
        IReportTemplateSerializer serializer = format switch
        { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        if (format == TemplateFormat.Frx)
        {
            await using FileStream fixture = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-matrix-value-format.frx"));
            report = await serializer.ReadAsync(fixture, new());
        }
        using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        report = await serializer.ReadAsync(saved, new());
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("0.0%", matrix.ValueFormat);
        Assert.Equal("0.0%", matrix.ExcelNumberFormat);
        var layout = await LayoutAsync(report);
        var table = Table(layout);
        Assert.Equal(new[] { "12.5%", "25.0%", "37.5%" }, table.Rows.Skip(1).Select(row => row.Cells[1].Text));
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using MemoryStream output = new(xlsx.Content);
        using ZipArchive archive = new(output, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream sheetStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XElement[] numbers = XDocument.Load(sheetStream).Descendants(s + "c").Where(cell => cell.Element(s + "v") is not null).ToArray();
        Assert.Equal(new[] { "0.125", "0.125", "0.25", "0.25", "0.375", "0.375" }, numbers.Select(cell => cell.Element(s + "v")!.Value));
        Assert.All(numbers, cell => Assert.Null(cell.Attribute("t")));
        using Stream stylesStream = archive.GetEntry("xl/styles.xml")!.Open();
        XDocument styles = XDocument.Load(stylesStream);
        string formatId = (string)Assert.Single(styles.Descendants(s + "numFmt"), item => (string?)item.Attribute("formatCode") == "0.0%").Attribute("numFmtId")!;
        XElement[] cellFormats = styles.Root!.Element(s + "cellXfs")!.Elements().ToArray();
        Assert.All(numbers, cell => Assert.Equal(formatId, (string?)cellFormats[int.Parse((string)cell.Attribute("s")!, CultureInfo.InvariantCulture)].Attribute("numFmtId")));
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        DocxExportTests.AssertValid(docx.Content);
        using MemoryStream wordOutput = new(docx.Content);
        using ZipArchive word = new(wordOutput, ZipArchiveMode.Read);
        using Stream wordStream = word.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Assert.Equal(new[] { "12.5%", "12.5%", "25.0%", "25.0%", "37.5%", "37.5%" },
            XDocument.Load(wordStream).Descendants(w + "t").Select(text => text.Value).Where(text => text.EndsWith('%')));
    }

    /// <summary>标准.NET格式与货币前缀仅影响文字，原始数值及独立Excel格式不受四舍五入影响。</summary>
    [Theory]
    [InlineData("N2", "#,##0.00")]
    [InlineData("\"元\"0.00", "\"元\"0.00")]
    [InlineData("0.0000", "0.0000")]
    public async Task DisplayFormattingDoesNotRoundRawAggregate(string format, string excelFormat)
    {
        var table = Table(await LayoutAsync(CreateReport(format, excelFormat)));
        Assert.Equal(0.125.ToString(format, CultureInfo.CurrentCulture), table.Rows[1].Cells[1].Text);
        Assert.Equal(.125, table.Rows[1].Cells[1].NumericValue);
        Assert.Equal(.375, table.Rows[^1].Cells[^1].NumericValue);
        Assert.Equal(excelFormat, table.Rows[1].Cells[1].FormatString);
    }

    /// <summary>没有Excel格式时保持历史文本识别行为，不假装.NET标准格式与Excel自定义格式相同。</summary>
    [Fact]
    public async Task DisplayOnlyFormatDoesNotSetRawExcelMetadata()
    {
        var cell = Table(await LayoutAsync(CreateReport("0.0%", null))).Rows[1].Cells[1];
        Assert.Equal("12.5%", cell.Text);
        Assert.Null(cell.NumericValue);
        Assert.Null(cell.FormatString);
    }

    /// <summary>无效.NET标准格式必须报告中文布局错误而非静默忽略。</summary>
    [Fact]
    public async Task InvalidDisplayFormatHasChineseDiagnostic()
    {
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => LayoutAsync(CreateReport("Q2", "0.00")));
        Assert.Contains("数值显示格式无效", error.Message);
        Assert.Contains("FormatMatrix", error.Message);
    }

    /// <summary>手工布局传入非有限原始值也必须拒绝，不能写入非法Excel数值。</summary>
    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public async Task ExcelRejectsNonFiniteRawLayoutValue(double value)
    {
        var layout = await LayoutAsync(CreateReport("0.00", "0.00"));
        Table(layout).Rows[1].Cells[1].NumericValue = value;
        await Assert.ThrowsAsync<InvalidOperationException>(() => new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }));
    }

    private static ReportDocument CreateReport(string? format, string? excelFormat) => new() { Pages = [new() { Bands = [new()
        { Kind = ReportBandKind.ReportTitle, Height = 40, Components = [new MatrixObject { Name = "FormatMatrix", DataSourceName = "Rows", Width = 120, Height = 40,
            RowExpression = "[Fields.Row]", ColumnExpression = "[Fields.Column]", ValueExpression = "[Fields.Value]", ValueFormat = format, ExcelNumberFormat = excelFormat }] }] }] };

    private static async Task<ReportLayoutDocument> LayoutAsync(ReportDocument report)
    {
        ReportExecutionContext context = new();
        context.SetTable(new("Rows", new[] { .125, .25 }.Select((value, index) => new ReportDataRow(new Dictionary<string, object?>
            { ["Row"] = "R" + index, ["Column"] = "C", ["Value"] = value })).ToArray()));
        BasicReportExpressionEvaluator evaluator = new();
        return await new ReportLayoutEngine().LayoutAsync(report, new() { ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }) });
    }

    private static TableLayoutContent Table(ReportLayoutDocument layout) => Assert.IsType<TableLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
}
