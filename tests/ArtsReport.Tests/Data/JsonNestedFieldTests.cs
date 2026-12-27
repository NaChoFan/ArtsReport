using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Serialization;
using ArtsReport.Server;

namespace ArtsReport.Tests.Data;

/// <summary>模板显式字段路径绑定嵌套JSON，不能丢失类型或覆盖同名叶字段。</summary>
public sealed class JsonNestedFieldTests
{
    /// <summary>字段别名和完整路径都取得同一精确金额，模板定义不被改写。</summary>
    [Theory]
    [InlineData("{\"Customer\":{\"Amount\":9007199254740993.25}}")]
    [InlineData("{\"Customer.Amount\":9007199254740993.25}")]
    public async Task ExplicitPathPreservesDecimalAndAlias(string json)
    {
        ReportDataField field = new() { Name = "CustomerAmount", Path = "Customer.Amount", DataType = "Decimal" };
        ReportDataRow row = await ReadAsync(json, field);
        Assert.Equal(9007199254740993.25m, Assert.IsType<decimal>(row.Get("CustomerAmount")));
        Assert.Equal(row.Get("CustomerAmount"), row.Get("Customer.Amount"));
        Assert.Equal("Customer.Amount", field.Path);
    }

    /// <summary>两条路径的同名叶子不争用一个别名，表达式必须能分别读取完整路径。</summary>
    [Fact]
    public async Task RepeatedLeafNamesRemainSeparate()
    {
        ReportDataRow row = await ReadAsync("{\"Customer\":{\"Name\":\"客户\"},\"Vendor\":{\"Name\":\"供应商\"}}",
            new() { Name = "Name", Path = "Customer.Name" }, new() { Name = "Name", Path = "Vendor.Name" });
        Assert.Equal("客户", row.Get("Customer.Name"));
        Assert.Equal("供应商", row.Get("Vendor.Name"));
        Assert.False(row.TryGet("Name", out _));
    }

    /// <summary>缺失或null中间对象绑定为空，不能回退到不相干的顶层同名金额。</summary>
    [Theory]
    [InlineData("{\"Amount\":99}")]
    [InlineData("{\"Amount\":99,\"Customer\":null}")]
    [InlineData("{\"Amount\":99,\"Customer\":{}}")]
    public async Task MissingNestedValueDoesNotUseTopLevelLeaf(string json)
    {
        ReportDataRow row = await ReadAsync(json, new ReportDataField { Name = "Amount", Path = "Customer.Amount", DataType = "Decimal" });
        Assert.True(row.TryGet("Customer.Amount", out object? value));
        Assert.Null(value);
        Assert.Null(row.Get("Amount"));
    }

    /// <summary>嵌套叶子继续执行数值声明检查，不能绕过金额类型契约。</summary>
    [Fact]
    public async Task InvalidNestedNumberHasFieldContext()
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadAsync(
            "{\"Customer\":{\"Amount\":\"sensitive-value\"}}", new ReportDataField { Name = "Amount", Path = "Customer.Amount", DataType = "Decimal" }));
        Assert.Contains("Orders", error.Message);
        Assert.Contains("Amount", error.Message);
        Assert.Contains("Customer.Amount", error.Message);
        Assert.DoesNotContain("sensitive-value", error.ToString());
    }

    /// <summary>错误的中间结构不能悄悄当作缺值，数组展开也不能冒充单行字段绑定。</summary>
    [Theory]
    [InlineData("{\"Customer\":7}")]
    [InlineData("{\"Customer\":[{\"Amount\":12.5}]}")]
    [InlineData("{\"Customer\":\"sensitive-value\"}")]
    public async Task InvalidIntermediateNodeFailsClearly(string json)
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadAsync(json,
            new ReportDataField { Name = "Amount", Path = "Customer.Amount", DataType = "Decimal" }));
        Assert.Contains("Customer.Amount", error.Message);
        Assert.DoesNotContain("sensitive-value", error.ToString());
    }

    /// <summary>路径编译保留空节点校验，不能把错误配置当作另一个有效路径。</summary>
    [Theory]
    [InlineData("Customer..Amount")]
    [InlineData(".Customer.Amount")]
    public async Task EmptyPathSegmentIsRejected(string path) =>
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadAsync("{}", new ReportDataField { Name = "Amount", Path = path }));

    /// <summary>字段路径与普通报表字段一致按大小写无关匹配。</summary>
    [Fact]
    public async Task PathLookupIgnoresCase()
    {
        ReportDataRow row = await ReadAsync("{\"CUSTOMER\":{\"amount\":12.5}}",
            new ReportDataField { Name = "Total", Path = "Customer.Amount", DataType = "Decimal" });
        Assert.Equal(12.5m, row.Get("customer.amount"));
        Assert.Equal(12.5m, row.Get("Total"));
    }

    /// <summary>已有扁平字段键优先，避免升级后将其改为另一个嵌套值。</summary>
    [Fact]
    public async Task FlatPathKeyHasPriority()
    {
        ReportDataRow row = await ReadAsync("{\"Customer.Amount\":12.5,\"Customer\":{\"Amount\":99}}",
            new ReportDataField { Name = "Amount", Path = "Customer.Amount", DataType = "Decimal" });
        Assert.Equal(12.5m, row.Get("Amount"));
    }

    /// <summary>禁用字段不执行路径绑定，未声明嵌套内容仍按历史方式保留原始JSON文本。</summary>
    [Fact]
    public async Task DisabledPathDoesNotFlattenJson()
    {
        ReportDataRow row = await ReadAsync("{\"Customer\":{\"Name\":\"客户\"}}",
            new ReportDataField { Name = "Name", Path = "Customer.Name", Enabled = false });
        Assert.False(row.TryGet("Customer.Name", out _));
        Assert.Contains("客户", Assert.IsType<string>(row.Get("Customer")));
    }

    /// <summary>整行null也是路径缺值，整行标量则不能伪装成合法嵌套对象。</summary>
    [Theory]
    [InlineData("null", false)]
    [InlineData("7", true)]
    public async Task NonObjectRowsHaveExplicitPathBehavior(string json, bool invalid)
    {
        ReportDataField field = new() { Name = "Amount", Path = "Customer.Amount", DataType = "Decimal" };
        if (invalid) await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadAsync(json, field));
        else
        {
            ReportDataRow row = await ReadAsync(json, field);
            Assert.True(row.TryGet("Customer.Amount", out object? value));
            Assert.Null(value);
        }
    }

    /// <summary>字段名本身就是完整路径时仍执行路径绑定，不要求调用者另造短别名。</summary>
    [Fact]
    public async Task FullPathFieldNameResolvesNestedValue()
    {
        ReportDataRow row = await ReadAsync("{\"Customer\":{\"Amount\":12.5}}",
            new ReportDataField { Name = "Customer.Amount", Path = "Customer.Amount", DataType = "Decimal" });
        Assert.Equal(12.5m, row.Get("Customer.Amount"));
    }

    /// <summary>原生嵌套列经三种模板往返后，运行时JSON进入CSV及XLSX日期/金额值。</summary>
    [Theory]
    [InlineData("nested.frx")]
    [InlineData("nested.json")]
    [InlineData("nested.xml")]
    public async Task FrxNestedColumnsReachCsvAndXlsx(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-json-nested.frx");
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        ReportDocument report = await templates.LoadAsync(path);
        using MemoryStream saved = new();
        await templates.SaveAsync(saved, fileName, report);
        ServerReportRenderRequest request = new()
        {
            TemplateContent = Encoding.UTF8.GetString(saved.ToArray()), TemplateFileName = fileName, DataSourceName = "Orders",
            DataJson = "[{\"Customer\":{\"Name\":\"嵌套客户\",\"Amount\":12.5,\"CreatedAt\":\"2026-10-22T13:14:15\"}}]",
        };
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            ServerReportRenderService service = new();
            string csv = Encoding.UTF8.GetString((await service.ExportCsvAsync(request)).Content);
            Assert.Contains("嵌套客户", csv); Assert.Contains("12.5", csv); Assert.Contains("2026-10-22", csv);
            using MemoryStream workbook = new((await service.ExportXlsxAsync(request)).Content);
            using ZipArchive zip = new(workbook, ZipArchiveMode.Read);
            using Stream sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            XDocument sheet = XDocument.Load(sheetStream);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Assert.Contains("嵌套客户", sheet.ToString());
            string[] values = sheet.Descendants(ns + "v").Select(value => value.Value).ToArray();
            Assert.Contains("12.5", values);
            Assert.Contains(values, value => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
                Math.Abs(number - new DateTime(2026, 10, 22, 13, 14, 15).ToOADate()) < 1e-8);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static async Task<ReportDataRow> ReadAsync(string json, params ReportDataField[] fields)
    {
        ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[" + json + "]", Fields = fields.ToList(),
        }, new());
        return Assert.Single(table.Rows);
    }
}
