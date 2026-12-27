using System.IO.Compression;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;

namespace ArtsReport.Tests.Transport;

/// <summary>数据库/接口传入UTF8或Base64模板的真实往返，不启动窗口、执行模板脚本或打印。</summary>
public sealed class TemplateStringTransportTests
{
    private const string Template = """{"name":"字符串接入","parameters":[{"name":"Caption","defaultValue":"中文金额"}],"pages":[{"bands":[]}]}""";

    /// <summary>三格式文本/编码/压缩自动识别；显式格式仍优先，不通过先解成普通文本绕过真实入口。</summary>
    [Theory]
    [InlineData("json", false, false)]
    [InlineData("xml", false, false)]
    [InlineData("frx", false, false)]
    [InlineData("json", true, false)]
    [InlineData("xml", true, false)]
    [InlineData("frx", true, false)]
    [InlineData("json", true, true)]
    [InlineData("xml", true, true)]
    [InlineData("frx", true, true)]
    public async Task ThreeFormatsLoadAsTextBase64AndGzip(string extension, bool base64, bool gzip)
    {
        using Report source = await Report.FromStringAsync(Template);
        string content = await source.SaveToStringAsync("report." + extension);
        if (base64)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            if (gzip)
            {
                using MemoryStream packed = new();
                using (GZipStream compressor = new(packed, CompressionLevel.Optimal, true)) await compressor.WriteAsync(bytes);
                bytes = packed.ToArray();
            }
            content = Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks);
        }
        using Report loaded = await Report.FromStringAsync(content);
        Assert.Equal("字符串接入", loaded.Document.Name); Assert.Equal("中文金额", loaded.GetParameterValue("Caption")); Assert.False(loaded.AllowScriptExecution);
    }

    /// <summary>输出Base64使用正式序列化入口，不携带运行参数或执行授权，自动加载可重开三格式。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task Base64SaveRoundTripsWithoutRuntimeAuthorization(string extension)
    {
        using Report source = await Report.FromStringAsync(Template); source.AllowScriptExecution = true;
        source.SetParameterValue("Caption", "运行值不应进入模板");
        string encoded = await source.SaveToStringBase64Async("report." + extension);
        using Report loaded = await Report.FromStringAsync(encoded);
        Assert.Equal("中文金额", loaded.GetParameterValue("Caption")); Assert.False(loaded.AllowScriptExecution);
    }

    /// <summary>损坏/伪造传输失败前不替换旧模型、准备快照、授权或已编译实例，也不把输入原文回显在对外错误里。</summary>
    [Theory]
    [InlineData("base64")]
    [InlineData("crc")]
    [InlineData("truncated")]
    [InlineData("binary")]
    [InlineData("nested")]
    public async Task BadTransportPreservesCurrentInstance(string mode)
    {
        using Report report = await Report.FromStringAsync(Template); report.Document.ScriptCode = "int Read() => 7;";
        report.AllowScriptExecution = true; await report.PrepareAsync(); object old = report.Document, prepared = report.PreparedPages!;
        byte[] bytes = await PackAsync(Encoding.UTF8.GetBytes(Template));
        string content = mode switch
        {
            "base64" => "患者隐私%%%不是Base64",
            "crc" => Convert.ToBase64String(bytes[..^8].Concat(new byte[8]).ToArray()),
            "truncated" => Convert.ToBase64String(bytes[..^4]),
            "binary" => Convert.ToBase64String(new byte[] { 0, 1, 2, 3, 255 }),
            _ => Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToBase64String(Encoding.UTF8.GetBytes(Template)))),
        };
        ReportTemplateSerializationException error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(content));
        Assert.DoesNotContain("患者隐私", error.Message); Assert.Same(old, report.Document); Assert.Same(prepared, report.PreparedPages);
        Assert.True(report.AllowScriptExecution); Assert.Equal(7, report.InvokeMethod("Read", []));
    }

    /// <summary>解码和解压均受可配置上限约束，压缩体很小也不能绕过；明确提高上限后可读取。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ByteLimitIsAppliedToDecodedAndExpandedContent(bool gzip)
    {
        string content = "{\"name\":\"" + new string('x', 20000) + "\"}";
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        string encoded = Convert.ToBase64String(gzip ? await PackAsync(bytes) : bytes);
        using Report report = await Report.FromStringAsync(Template); object before = report.Document;
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(encoded, null, 1024, CancellationToken.None)); Assert.Same(before, report.Document);
        await report.LoadFromStringAsync(encoded, null, 30000, CancellationToken.None); Assert.Equal(new string('x', 20000), report.Document.Name);
    }

    /// <summary>预取消、错误格式和非法上限在替换前拒绝，不降级有损FRX导入。</summary>
    [Fact]
    public async Task CancellationExplicitFormatAndStrictFrxRemainEnforced()
    {
        using Report report = await Report.FromStringAsync(Template); object before = report.Document;
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadFromStringAsync("bad", cancellationToken: canceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SaveToStringBase64Async(cancellationToken: canceled.Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.LoadFromStringAsync(Template, null, 0, CancellationToken.None));
        // 原有第三参数default仍唯一绑定CancellationToken，不能因新增上限入口产生源码歧义。
        await report.LoadFromStringAsync(Template, null, default);
        before = report.Document;
        string xml = await report.SaveToStringAsync("report.xml");
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)), "explicit.json"));
        const string lossy = "<Report><ReportPage Name=\"P\"><DataBand Name=\"B\"><TableObject Name=\"T\"><TableColumn/><TableRow><TableCell Border.Style=\"Dash\"/></TableRow></TableObject></DataBand></ReportPage></Report>";
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(lossy))));
        Assert.Same(before, report.Document);
    }

    /// <summary>根节点识别与注册顺序无关，流位置保持，XML探测/FRX实际解析都禁止DTD。</summary>
    [Fact]
    public async Task AutoDetectionUsesRootNotRegistrationOrderAndBlocksDtd()
    {
        byte[] frx = Encoding.UTF8.GetBytes("<Report ReportInfo.Name=\"原生根\" />"); using MemoryStream stream = new(frx);
        Assert.Equal(TemplateFormat.Frx, TemplateFormatDetector.DetectByContent(stream)); Assert.Equal(0, stream.Position);
        ReportTemplateService service = new([new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer(), new JsonReportTemplateSerializer()]);
        Assert.Equal("原生根", (await service.LoadAsync(stream)).Name); Assert.True(stream.CanRead);
        const string dtd = "<!DOCTYPE Report [<!ENTITY probe '不应展开'>]><Report ReportName='&probe;'/>";
        using Report report = await Report.FromStringAsync(Template);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(dtd, "forced.frx"));
    }

    /// <summary>支持UTF8 BOM文本和Base64承载的带BOM XML，不以UTF8替换字符吞掉非法.NET字符串。</summary>
    [Fact]
    public async Task BomAndInvalidUnicodeAreHandledExplicitly()
    {
        using Report text = await Report.FromStringAsync("\uFEFF" + Template); Assert.Equal("字符串接入", text.Document.Name);
        byte[] xml = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("<?xml version=\"1.0\" encoding=\"utf-16\"?><Report ReportInfo.Name=\"UTF16\" />")).ToArray();
        using Report loaded = await Report.FromStringAsync(Convert.ToBase64String(xml)); Assert.Equal("UTF16", loaded.Document.Name);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => loaded.LoadFromStringAsync("{\"name\":\"\uD800\"}"));
    }

    private static async Task<byte[]> PackAsync(byte[] content)
    {
        using MemoryStream output = new();
        using (GZipStream gzip = new(output, CompressionLevel.Optimal, true)) await gzip.WriteAsync(content);
        return output.ToArray();
    }
}
