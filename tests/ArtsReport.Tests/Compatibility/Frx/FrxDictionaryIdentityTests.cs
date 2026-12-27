using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>数据字典的查询参数和报表参数不得混用，字段启用状态必须往返保留。</summary>
public sealed class FrxDictionaryIdentityTests
{
    /// <summary>SQL 字符串默认值必须区分 null、空字符串与空白字符串，不得因写回模板被删除。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("hello")]
    public async Task QueryDefaultValuesPreserveEmptyAndWhitespace(string? value)
    {
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        ArtsReport.Core.ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Rows", Parameters = [new() { Name = "p", DefaultValue = value }] });
        using MemoryStream output = new();
        await service.SaveAsync(output, "test.frx", report);
        output.Position = 0;
        var restored = await service.LoadAsync(output, "test.frx");
        Assert.Equal(value, Assert.Single(Assert.Single(restored.DataSources).Parameters).DefaultValue);
    }

    /// <summary>参数长度格式错误时必须拒绝导入，不能回退驱动默认而继续执行。</summary>
    [Theory]
    [InlineData("abc")]
    [InlineData("2147483648")]
    [InlineData("-2")]
    public async Task InvalidParameterSizeIsRejected(string value)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes($"<Report><Dictionary><TableDataSource Name='Rows'><CommandParameter Name='p' Size='{value}' /></TableDataSource></Dictionary></Report>"));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
    }

    /// <summary>精度扩展在三格式往返，显式零小数位与未配置保持可区分。</summary>
    [Theory]
    [InlineData("precision.frx")]
    [InlineData("precision.artsreport.json")]
    [InlineData("precision.artsreport.xml")]
    public async Task DecimalMetadataRoundTrips(string fileName)
    {
        ReportTemplateService service = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        ArtsReport.Core.ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Rows", Parameters = [
            new() { Name = "amount", DataType = "Decimal", Precision = 18, Scale = 0 },
            new() { Name = "inferred", DataType = "Decimal" }] });
        using MemoryStream output = new();
        await service.SaveAsync(output, fileName, report);
        output.Position = 0;
        var restored = await service.LoadAsync(output, fileName);
        var parameters = Assert.Single(restored.DataSources).Parameters;
        Assert.Equal((byte)18, parameters[0].Precision);
        Assert.Equal((byte)0, parameters[0].Scale);
        Assert.Null(parameters[1].Precision);
        Assert.Null(parameters[1].Scale);
        if (fileName.EndsWith(".frx"))
        {
            string xml = Encoding.UTF8.GetString(output.ToArray());
            Assert.Contains("ArtsReport.Precision=\"18\"", xml);
            Assert.Contains("ArtsReport.Scale=\"0\"", xml);
        }
    }

    /// <summary>损坏的精度扩展不能通过截断或默认值回退静默改变数据库行为。</summary>
    [Theory]
    [InlineData("ArtsReport.Precision", "256")]
    [InlineData("ArtsReport.Scale", "-1")]
    [InlineData("ArtsReport.Scale", "abc")]
    public async Task InvalidDecimalMetadataIsRejected(string name, string value)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes($"<Report><Dictionary><TableDataSource Name='Rows'><CommandParameter Name='p' {name}='{value}' /></TableDataSource></Dictionary></Report>"));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
    }

    /// <summary>过程参数方向和长度通过三种模板格式保存，不能退化为输入参数。</summary>
    [Theory]
    [InlineData("roundtrip.frx")]
    [InlineData("roundtrip.artsreport.json")]
    [InlineData("roundtrip.artsreport.xml")]
    public async Task ProcedureDirectionsSurviveAllTemplateFormats(string fileName)
    {
        ReportTemplateService service = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        var report = await service.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-procedure-parameters.frx"));
        using MemoryStream output = new();
        await service.SaveAsync(output, fileName, report);
        output.Position = 0;
        var restored = await service.LoadAsync(output, fileName);
        var source = Assert.Single(restored.DataSources);
        Assert.True(source.IsStoredProcedure);
        Assert.Equal(new[] { System.Data.ParameterDirection.InputOutput, System.Data.ParameterDirection.Output, System.Data.ParameterDirection.ReturnValue },
            source.Parameters.Select(parameter => parameter.Direction));
        Assert.Equal(255, source.Parameters[1].Size);
    }

    /// <summary>无效方向不能静默当作默认 Input。</summary>
    [Fact]
    public async Task InvalidDirectionIsRejected()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes("<Report><Dictionary><TableDataSource Name='Rows'><CommandParameter Name='p' Direction='Unknown' /></TableDataSource></Dictionary></Report>"));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
    }

    /// <summary>商业版查询参数整数类型编码不能被误写成 System.数字，也不能猜测其 Provider 类型。</summary>
    [Fact]
    public async Task ProviderParameterTypeCodeRoundTripsAsInteger()
    {
        const string xml = "<Report><Dictionary><TableDataSource Name='Rows'><CommandParameter Name='p' DataType='22' DefaultValue='hello' Size='255' /></TableDataSource></Dictionary><ReportPage /></Report>";
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        var report = await service.LoadAsync(input, "test.frx");
        Assert.Equal("22", report.DataSources[0].Parameters[0].DataType);
        Assert.Equal(255, report.DataSources[0].Parameters[0].Size);
        using MemoryStream output = new();
        await service.SaveAsync(output, "test.frx", report);
        string written = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("DataType=\"22\"", written);
        Assert.DoesNotContain("System.22", written);
        Assert.Contains("Size=\"255\"", written);
    }

    /// <summary>字典样例保留汇总定义，专属数据源仍准确报告一次降级。</summary>
    [Fact]
    public async Task DictionaryNegativeSampleReportsExpectedLosses()
    {
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        ReportLoadOptions options = new();
        var report = await service.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-dictionary-diagnostics.frx"), options);
        ReportTotal total = Assert.Single(report.Totals);
        Assert.Equal("SalesTotal", total.Name);
        Assert.Equal(ReportTotalKind.Sum, total.TotalType);
        Assert.Equal("[Fields.Amount]", total.Expression);
        Assert.Equal("FRX_DATASOURCE_FALLBACK", Assert.Single(options.Diagnostics).Code);
    }

    /// <summary>跳过的对话页中的同名元素不得污染全局字典、参数或样式。</summary>
    [Fact]
    public async Task DialogDescendantsCannotPolluteDictionary()
    {
        const string xml = """
            <Report><Dictionary><Parameter Name="Year" Value="2026" /></Dictionary>
            <DialogPage><Parameter Name="Ghost" /><TableDataSource Name="GhostTable" />
            <SqlDataConnection Name="GhostConnection" /><Style Name="GhostStyle" />
            <Relation Name="GhostRelation" /></DialogPage><ReportPage /></Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportLoadOptions options = new();
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Equal("Year", Assert.Single(report.Parameters).Name);
        Assert.Empty(report.DataSources);
        Assert.Empty(report.DataConnections);
        Assert.Empty(report.DataRelations);
        Assert.Empty(report.Styles);
        Assert.Single(options.Diagnostics);
    }

    /// <summary>汇总和连接的未知子元素、专属数据源都必须可诊断，不泄漏属性值。</summary>
    [Theory]
    [InlineData("<Total Name='Total1'><PluginOptions Password='secret' /></Total>", "FRX_DICTIONARY_CONTENT_UNSUPPORTED")]
    [InlineData("<SqlDataConnection Name='Db'><PluginOptions Password='secret' /></SqlDataConnection>", "FRX_DICTIONARY_CONTENT_UNSUPPORTED")]
    [InlineData("<CubeDataSource Name='Cube' />", "FRX_DATASOURCE_FALLBACK")]
    public async Task ReportsDictionaryLossAndHonorsStrictMode(string content, string code)
    {
        byte[] xml = Encoding.UTF8.GetBytes($"<Report><Dictionary>{content}</Dictionary><ReportPage /></Report>");
        using MemoryStream input = new(xml);
        ReportLoadOptions options = new();
        await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Equal(code, Assert.Single(options.Diagnostics).Code);
        Assert.DoesNotContain("secret", string.Join(";", options.Diagnostics));
        input.Position = 0;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer()
            .ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>同名查询参数不会遮蔽真正的报表参数；禁用字段保持禁用。</summary>
    [Fact]
    public async Task QueryParametersStayScopedAndDisabledFieldsRoundTrip()
    {
        const string xml = """
            <Report><Dictionary>
              <TableDataSource Name="Orders" SelectCommand="select * from Orders">
                <Parameter Name="Year" Value="1999" />
                <Column Name="Secret" Enabled="false" />
                <Column Name="Total" />
              </TableDataSource>
              <Parameter Name="Year" Value="2026" />
            </Dictionary><ReportPage Name="Page1" /></Report>
            """;
        ReportTemplateService service = new([new FrxReportTemplateSerializer()]);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        var report = await service.LoadAsync(input, "test.frx");
        Assert.Equal("2026", Assert.Single(report.Parameters).DefaultValue);
        var source = Assert.Single(report.DataSources);
        Assert.Equal("1999", Assert.Single(source.Parameters).DefaultValue);
        Assert.False(source.Fields[0].Enabled);
        Assert.True(source.Fields[1].Enabled);
        using MemoryStream output = new();
        await service.SaveAsync(output, "test.frx", report);
        output.Position = 0;
        var restored = await service.LoadAsync(output, "test.frx");
        Assert.Equal("2026", Assert.Single(restored.Parameters).DefaultValue);
        Assert.False(restored.DataSources[0].Fields[0].Enabled);
    }
}
