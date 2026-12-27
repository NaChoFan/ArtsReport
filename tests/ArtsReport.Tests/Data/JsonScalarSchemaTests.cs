using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Serialization;
using ArtsReport.Server;

namespace ArtsReport.Tests.Data;

/// <summary>日期、时间、布尔和标识符必须保留模板声明的CLR类型。</summary>
public sealed class JsonScalarSchemaTests
{
    /// <summary>显式架构将JSON标准字符串转为可供布局使用的日期/时间/标识符。</summary>
    [Theory]
    [InlineData("System.DateTime", "2026-10-22T13:14:15", typeof(DateTime))]
    [InlineData("DateTimeOffset", "2026-10-22T13:14:15+08:00", typeof(DateTimeOffset))]
    [InlineData("DateOnly", "2026-10-22", typeof(DateOnly))]
    [InlineData("System.TimeOnly", "13:14:15.1234567", typeof(TimeOnly))]
    [InlineData("TimeSpan", "2.13:14:15", typeof(TimeSpan))]
    [InlineData("Guid", "58e2bbdb-e294-48b8-b0b5-e3f04146e4cb", typeof(Guid))]
    public async Task DeclaredStringScalarBecomesTypedValue(string dataType, string text, Type expectedType)
    {
        object? value = await ReadAsync(dataType, JsonSerializer.Serialize(text));
        Assert.Equal(expectedType, value!.GetType());
        if (value is DateTime date) { Assert.Equal(new DateTime(2026, 10, 22, 13, 14, 15), date); Assert.Equal(DateTimeKind.Unspecified, date.Kind); }
        if (value is DateTimeOffset offset)
        {
            Assert.Equal(new DateTimeOffset(2026, 10, 22, 13, 14, 15, TimeSpan.FromHours(8)), offset);
            Assert.Equal(TimeSpan.FromHours(8), offset.Offset);
        }
        if (value is DateOnly day) Assert.Equal(new DateOnly(2026, 10, 22), day);
        if (value is TimeOnly time) Assert.Equal(new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1_234_567L)), time);
        if (value is TimeSpan duration) Assert.Equal(TimeSpan.ParseExact(text, "c", CultureInfo.InvariantCulture), duration);
        if (value is Guid identifier) Assert.Equal(Guid.Parse(text), identifier);
    }

    /// <summary>日期输入契约不依赖运行机器区域；错误类型不能隐式转为业务值。</summary>
    [Theory]
    [InlineData("DateTime", "\"22/10/2026\"")]
    [InlineData("DateTime", "123")]
    [InlineData("DateOnly", "\"2026-02-30\"")]
    [InlineData("TimeOnly", "\"25:00:00\"")]
    [InlineData("TimeSpan", "\"not-a-duration\"")]
    [InlineData("Guid", "\"not-a-guid\"")]
    [InlineData("Boolean", "\"true\"")]
    [InlineData("bool", "1")]
    [InlineData("DateTimeOffset", "\"2026-10-22T13:14:15\"")]
    [InlineData("DateTimeOffset", "\"2026-10-22T13:14:15+25:00\"")]
    public async Task InvalidScalarHasFieldContext(string dataType, string json)
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadAsync(dataType, json));
        Assert.Contains("Orders", error.Message);
        Assert.Contains("Value", error.Message);
        Assert.Contains(dataType, error.Message);
        if (json.StartsWith('"') && json.Length > 6) Assert.DoesNotContain(json[1..^1], error.ToString());
    }

    /// <summary>所有新增声明都保留null，不补日期最小值或false。</summary>
    [Theory]
    [InlineData("DateTime")]
    [InlineData("DateTimeOffset")]
    [InlineData("DateOnly")]
    [InlineData("TimeOnly")]
    [InlineData("TimeSpan")]
    [InlineData("Guid")]
    [InlineData("Boolean")]
    public async Task NullIsNotFabricated(string dataType) => Assert.Null(await ReadAsync(dataType, "null"));

    /// <summary>未声明日期类型的日期样式文本仍是文本，避免误改编号和普通字符串。</summary>
    [Fact]
    public async Task StringSchemaDoesNotGuessDate() => Assert.Equal("2026-10-22", await ReadAsync("String", "\"2026-10-22\""));

    /// <summary>布尔别名接收真实JSON布尔值，不把false当作未传入。</summary>
    [Theory]
    [InlineData("bool", false)]
    [InlineData("Boolean", true)]
    [InlineData("System.Boolean", false)]
    public async Task BooleanAliasesKeepValue(string dataType, bool value) => Assert.Equal(value, await ReadAsync(dataType, value ? "true" : "false"));

    /// <summary>日期解析不随宿主区域变化；UTC标记不会丢失。</summary>
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public async Task IsoDateIsIndependentOfCulture(string culture)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            DateTime date = Assert.IsType<DateTime>(await ReadAsync("DateTime", "\"2026-10-22T13:14:15Z\""));
            Assert.Equal(DateTimeKind.Utc, date.Kind);
            Assert.Equal(new DateTime(2026, 10, 22, 13, 14, 15, DateTimeKind.Utc), date);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    /// <summary>原生结构FRX字典三格式往返、运行时JSON与真实XLSX包共同证明日期不是文本。</summary>
    [Theory]
    [InlineData("typed.frx")]
    [InlineData("typed.json")]
    [InlineData("typed.xml")]
    public async Task FrxSchemaDateSurvivesTemplateRoundTripAndXlsx(string fileName)
    {
        string fixture = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-json-date.frx");
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        ReportDocument report = await templates.LoadAsync(fixture);
        using MemoryStream template = new();
        await templates.SaveAsync(template, fileName, report);
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            ServerReportRenderResult result = await new ServerReportRenderService().ExportXlsxAsync(new()
            {
                TemplateContent = Encoding.UTF8.GetString(template.ToArray()), TemplateFileName = fileName,
                DataSourceName = "Orders", DataJson = "[{\"CreatedAt\":\"2026-10-22T13:14:15\",\"Active\":true}]",
            });
            using MemoryStream output = new(result.Content);
            using ZipArchive archive = new(output, ZipArchiveMode.Read);
            using Stream worksheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            XDocument sheet = XDocument.Load(worksheet);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XElement date = Assert.Single(sheet.Descendants(ns + "c").Where(cell => cell.Element(ns + "v") is not null && (string?)cell.Attribute("t") != "b"));
            Assert.NotEqual("inlineStr", (string?)date.Attribute("t"));
            Assert.Equal(new DateTime(2026, 10, 22, 13, 14, 15).ToOADate(), double.Parse(date.Element(ns + "v")!.Value, CultureInfo.InvariantCulture), 8);
            Assert.Contains(sheet.Descendants(ns + "c"), cell => (string?)cell.Attribute("t") == "b" && (string?)cell.Element(ns + "v") == "1");
            using Stream styleStream = archive.GetEntry("xl/styles.xml")!.Open();
            XDocument styles = XDocument.Load(styleStream);
            int styleIndex = int.Parse(date.Attribute("s")!.Value, CultureInfo.InvariantCulture);
            string? formatId = (string?)styles.Root!.Element(ns + "cellXfs")!.Elements(ns + "xf").ElementAt(styleIndex).Attribute("numFmtId");
            Assert.Contains(styles.Descendants(ns + "numFmt"), format => (string?)format.Attribute("numFmtId") == formatId &&
                ((string?)format.Attribute("formatCode"))?.Contains("yyyy", StringComparison.Ordinal) == true);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static async Task<object?> ReadAsync(string dataType, string json)
    {
        ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[{\"Value\":" + json + "}]",
            Fields = [new ReportDataField { Name = "Value", DataType = dataType }],
        }, new());
        return Assert.Single(table.Rows).Get("Value");
    }
}
