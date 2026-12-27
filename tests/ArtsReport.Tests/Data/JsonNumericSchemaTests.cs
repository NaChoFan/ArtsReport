using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Server;

namespace ArtsReport.Tests.Data;

/// <summary>JSON按模板数值架构读取；金额不能先经double舍入再转decimal。</summary>
public sealed class JsonNumericSchemaTests
{
    /// <summary>CLR全名与常见简写均直接从JSON数值读取为声明类型。</summary>
    [Theory]
    [InlineData("System.Decimal", "9007199254740993.25", typeof(decimal))]
    [InlineData("decimal", "0.1000000000000000000000000001", typeof(decimal))]
    [InlineData("Decimal", "79228162514264337593543950335", typeof(decimal))]
    [InlineData("System.Byte", "255", typeof(byte))]
    [InlineData("sbyte", "-128", typeof(sbyte))]
    [InlineData("Int16", "-32768", typeof(short))]
    [InlineData("ushort", "65535", typeof(ushort))]
    [InlineData("System.Int32", "2147483647", typeof(int))]
    [InlineData("uint", "4294967295", typeof(uint))]
    [InlineData("long", "9223372036854775807", typeof(long))]
    [InlineData("System.UInt64", "18446744073709551615", typeof(ulong))]
    [InlineData("float", "1.25", typeof(float))]
    [InlineData("System.Double", "1e100", typeof(double))]
    public async Task DeclaredNumericTypeIsHonored(string dataType, string jsonNumber, Type expectedType)
    {
        object? value = await ReadValueAsync(dataType, jsonNumber);
        Assert.NotNull(value);
        Assert.Equal(expectedType, value.GetType());
        object expected = Convert.ChangeType(jsonNumber, expectedType, CultureInfo.InvariantCulture);
        Assert.Equal(expected, value);
    }

    /// <summary>不兼容、超范围及非有限浮点值必须失败，不能静默推断成另一类型。</summary>
    [Theory]
    [InlineData("Decimal", "1e100")]
    [InlineData("Int32", "2147483648")]
    [InlineData("Int32", "1.5")]
    [InlineData("UInt64", "-1")]
    [InlineData("Byte", "256")]
    [InlineData("Single", "1e100")]
    [InlineData("Double", "1e400")]
    [InlineData("Decimal", "\"12.5\"")]
    [InlineData("Decimal", "true")]
    public async Task InvalidDeclaredNumberReportsSourceAndField(string dataType, string jsonValue)
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadValueAsync(dataType, jsonValue));
        Assert.Contains("Orders", error.Message);
        Assert.Contains("Amount", error.Message);
        Assert.Contains(dataType, error.Message);
        Assert.DoesNotContain(jsonValue, error.Message);
    }

    /// <summary>空值仍是空值，不把数据库风格的缺值伪造成零。</summary>
    [Theory]
    [InlineData("System.Decimal")]
    [InlineData("Int32")]
    public async Task NullRemainsNull(string dataType) => Assert.Null(await ReadValueAsync(dataType, "null"));

    /// <summary>未知架构保留历史推断，避免把未声明业务字段强制改为decimal。</summary>
    [Theory]
    [InlineData("String", "12.5", typeof(double))]
    [InlineData("CustomType", "12", typeof(long))]
    public async Task NonNumericSchemaKeepsLegacyInference(string dataType, string jsonNumber, Type expectedType)
    {
        object? value = await ReadValueAsync(dataType, jsonNumber);
        Assert.Equal(expectedType, value!.GetType());
    }

    /// <summary>实际FRX字典通过服务端运行时JSON替换、表达式和CSV导出后仍保留金额小数。</summary>
    [Fact]
    public async Task FrxRuntimeJsonKeepsDecimalThroughCsvExport()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "samples", "fastreport", "advanced-native-json-decimal.frx");
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            ServerReportRenderResult result = await new ServerReportRenderService().ExportCsvAsync(new()
            {
                TemplateContent = await File.ReadAllTextAsync(path), TemplateFileName = "decimal.frx",
                DataSourceName = "Orders", DataJson = "[{\"Amount\":9007199254740993.25}]",
            });
            Assert.Contains("9007199254740993.25", Encoding.UTF8.GetString(result.Content));
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    /// <summary>内存JSON也遵守预先取消，不因没有文件IO而忽略宿主取消。</summary>
    [Fact]
    public async Task InlineJsonHonorsCancellation()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new JsonDataSourceResolver().ResolveAsync(
            new ReportDataSource { Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[]" }, new(), cancellation.Token));
    }

    /// <summary>查询选中的对象、数组及标量Value行都复用同一类型读取入口。</summary>
    [Theory]
    [InlineData("{\"rows\":{\"Amount\":12.5}}", "Amount")]
    [InlineData("{\"rows\":[{\"Amount\":12.5}]}", "Amount")]
    [InlineData("{\"rows\":[12.5]}", "Value")]
    public async Task QueryAndScalarRowsHonorSchema(string json, string fieldName)
    {
        ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = json, Query = "rows",
            Fields = [new ReportDataField { Name = fieldName, DataType = "Decimal" }],
        }, new());
        Assert.Equal(12.5m, Assert.IsType<decimal>(Assert.Single(table.Rows).Get(fieldName)));
    }

    /// <summary>真实服务入口把字段不兼容归为数据错误，不向调用者回显敏感值。</summary>
    [Fact]
    public async Task ServerReturnsStructuredDataErrorForIncompatibleNumber()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-json-decimal.frx");
        ServerReportException error = await Assert.ThrowsAsync<ServerReportException>(() => new ServerReportRenderService().ExportCsvAsync(new()
        {
            TemplateContent = File.ReadAllText(path), TemplateFileName = "decimal.frx",
            DataSourceName = "Orders", DataJson = "[{\"Amount\":\"sensitive-business-value\"}]",
        }));
        Assert.Equal("REPORT_DATA_INVALID", error.Code);
        Assert.Contains("Orders", error.Message);
        Assert.Contains("Amount", error.Message);
        Assert.DoesNotContain("sensitive-business-value", error.ToString());
    }

    private static async Task<object?> ReadValueAsync(string dataType, string jsonValue)
    {
        ReportDataSource source = new()
        {
            Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[{\"amount\":" + jsonValue + "}]",
            Fields = [new ReportDataField { Name = "Amount", DataType = dataType }],
        };
        ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(source, new());
        return Assert.Single(table.Rows).Get("Amount");
    }
}
