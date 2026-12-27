using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Text;

/// <summary>未知/非法原生格式不能静默标记为支持，严格和宽松导入共用能力门禁。</summary>
public sealed class NativeFormatDiagnosticTests
{
    /// <summary>三种实际映射入口保留XML位置诊断，严格模式拒绝有损恢复。</summary>
    [Theory]
    [InlineData("TextObject", "DatePlugin")]
    [InlineData("TextObject", "CustomPlugin")]
    [InlineData("TextObject", "FutureFormat")]
    [InlineData("CellularTextObject", "DatePlugin")]
    [InlineData("CellularTextObject", "CustomPlugin")]
    [InlineData("TableCell", "DatePlugin")]
    [InlineData("TableCell", "CustomPlugin")]
    public async Task UnknownKindReportsPositionAndStrictlyRejects(string type, string kind)
    {
        string xml = Source(type, $"Format=\"{kind}\" Format.Format=\"yyyy-MM-dd\"");
        using var stream = Input(xml);
        var serializer = new FrxReportTemplateSerializer();
        ReportLoadOptions options = new();
        await serializer.ReadAsync(stream, options);
        var diagnostic = Assert.Single(options.Diagnostics);
        Assert.Equal(type == "TableCell" ? "FRX_TABLE_FORMAT_UNSUPPORTED" : "FRX_TEXT_FORMAT_UNSUPPORTED", diagnostic.Code);
        Assert.Contains(type + "[Amount]", diagnostic.Path);
        Assert.True(diagnostic.Line > 0); Assert.True(diagnostic.Column > 0);
        stream.Position = 0;
        var strict = new ReportLoadOptions { RejectUnsupportedContent = true };
        var exception = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(stream, strict));
        Assert.Contains(diagnostic.Code, exception.Message); Assert.Single(strict.Diagnostics);
    }

    /// <summary>未知属性、容错布尔和语义范围必须先诊断，不能用默认值遮住非法配置。</summary>
    [Theory]
    [InlineData("Format=\"Percent\" Format.Future=\"x\"")]
    [InlineData("Format=\"Number\" Format.UseLocale=\"maybe\"")]
    [InlineData("Format=\"Number\" Format.DecimalDigits=\"100\"")]
    [InlineData("Format=\"Percent\" Format.UseLocale=\"false\" Format.NegativePattern=\"12\"")]
    [InlineData("Format=\"Currency\" Format.UseLocale=\"false\" Format.PositivePattern=\"4\"")]
    [InlineData("Format.DecimalDigits=\"2\"")]
    [InlineData("Format=\"General\" Format.DecimalDigits=\"2\"")]
    public async Task InvalidOrOrphanPropertiesAreDiagnosed(string properties)
    {
        using var input = Input(Source("TextObject", properties));
        ReportLoadOptions options = new(); var serializer = new FrxReportTemplateSerializer();
        await serializer.ReadAsync(input, options); Assert.Equal("FRX_TEXT_FORMAT_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>已支持类型、默认General及旧格式码不被误拒绝，保持现有模板兼容。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("Format=\"General\"")]
    [InlineData("Format.Format=\"0.00\"")]
    [InlineData("Format=\"Number\" Format.UseLocale=\"true\" Format.DecimalDigits=\"2\"")]
    [InlineData("Format=\"Percent\" Format.UseLocale=\"false\" Format.DecimalDigits=\"2\" Format.PercentSymbol=\"%\" Format.PositivePattern=\"1\" Format.NegativePattern=\"1\"")]
    public async Task SupportedAndLegacyFormatsStayAccepted(string properties)
    {
        using var input = Input(Source("TextObject", properties));
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Empty(options.Diagnostics); Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
    }

    /// <summary>非法整数严格入口先给定位诊断，宽松入口仍拒绝猜测，沿用既有异常契约。</summary>
    [Fact]
    public async Task InvalidIntegerIsNotSilentlyDefaulted()
    {
        using var input = Input(Source("TextObject", "Format=\"Number\" Format.DecimalDigits=\"oops\""));
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var exception = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, options));
        Assert.Contains("FRX_TEXT_FORMAT_UNSUPPORTED", exception.Message); Assert.Single(options.Diagnostics);
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    private static string Source(string type, string properties)
    {
        string content = type == "TableCell"
            ? $"<TableObject Name=\"Table\" Width=\"151.2\" Height=\"18.9\"><TableColumn Width=\"151.2\"/><TableRow Height=\"18.9\"><TableCell Name=\"Amount\" Text=\"[Rows.V]\" {properties}/></TableRow></TableObject>"
            : $"<{type} Name=\"Amount\" Width=\"151.2\" Height=\"18.9\" Text=\"[Rows.V]\" {properties}/>";
        return $"<Report>\n<ReportPage Name=\"Page1\">\n<DataBand Name=\"Rows\" Height=\"37.8\" DataSource=\"Rows\">\n{content}\n</DataBand></ReportPage></Report>";
    }
}
