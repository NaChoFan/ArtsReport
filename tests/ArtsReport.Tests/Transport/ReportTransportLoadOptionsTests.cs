using System.IO.Compression;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using Voucher = ArtsReport.Tests.Compatibility.Frx.FrxBusinessObjectConversionTests.Voucher;

namespace ArtsReport.Tests.Transport;

/// <summary>数据库和流加载选项的业务闭环，不访问设备、网络或窗口。</summary>
public sealed class ReportTransportLoadOptionsTests
{
    /// <summary>迁移选项穿透所有传输，延迟取数且父导航与空第二单隔离；旧default调用仍可编译。</summary>
    [Theory]
    [InlineData("text")]
    [InlineData("base64")]
    [InlineData("gzip")]
    [InlineData("stream")]
    [InlineData("nonseek")]
    public async Task MigrationOptionsReachEveryTransport(string transport)
    {
        string native = (await NativeAsync()).Replace("[Orders.显示明细.Label]", "[Orders.显示明细.Label] / [Orders.Name]", StringComparison.Ordinal);
        using Report report = new();
        ReportLoadOptions options = Strict();
        if (transport is "stream" or "nonseek")
        {
            byte[] bytes = Encoding.UTF8.GetBytes("prefix" + native);
            using MemoryStream buffer = new(bytes); buffer.Position = 6;
            using Stream input = transport == "nonseek" ? new NonSeekingStream(buffer) : buffer;
            await report.LoadAsync(input, "native.frx", options, CancellationToken.None);
            Assert.True(input.CanRead); Assert.Equal(buffer.Length, buffer.Position);
        }
        else await report.LoadFromStringAsync(await EncodeAsync(native, transport), null, options, CancellationToken.None);
        Assert.Empty(options.Diagnostics);
        Voucher first = new() { Name = "合成0012", Lines = [new() { Label = "合成诊查费" }] }, second = new() { Name = "合成0013" };
        report.RegisterData(new[] { first, second }, "Orders", 1);
        Assert.Equal(0, first.Reads); Assert.Equal(0, second.Reads);
        string[] values = (await report.PrepareAsync()).Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components)
            .Select(c => Assert.IsType<TextLayoutContent>(c.Content).Text).ToArray();
        Assert.Equal(new[] { "合成0012", "合成诊查费 / 合成0012", "合成0013" }, values);
        Assert.Equal(1, first.Reads); Assert.Equal(1, second.Reads);

        // 三参数default仍绑定原取消令牌重载，不要求旧调用方改代码。
        using Report legacy = new();
        await legacy.LoadFromStringAsync("""{"name":"旧调用","pages":[]}""", null, default);
        using MemoryStream oldStream = new(Encoding.UTF8.GetBytes("""{"name":"旧流","pages":[]}"""));
        await legacy.LoadAsync(oldStream, "old.json", default);
        Assert.Equal("旧流", legacy.Document.Name);
    }

    /// <summary>三格式实际序列化文本，经不同编码后重开，显式格式优先于误导后缀，业务BOM不丢失。</summary>
    [Theory]
    [InlineData("json", "text", TemplateFormat.Json)]
    [InlineData("xml", "text", TemplateFormat.Xml)]
    [InlineData("frx", "text", TemplateFormat.Frx)]
    [InlineData("json", "base64", TemplateFormat.Json)]
    [InlineData("xml", "base64", TemplateFormat.Xml)]
    [InlineData("frx", "base64", TemplateFormat.Frx)]
    [InlineData("json", "gzip", TemplateFormat.Json)]
    [InlineData("xml", "gzip", TemplateFormat.Xml)]
    [InlineData("frx", "gzip", TemplateFormat.Frx)]
    public async Task ExplicitFormatAndStringLimitsRoundTrip(string extension, string transport, TemplateFormat format)
    {
        using Report source = await Report.FromStringAsync("""{"name":"\uFEFF合成票据","pages":[]}""");
        string text = await source.SaveToStringAsync("saved." + extension);
        using Report loaded = new();
        ReportLoadOptions options = new() { RejectUnsupportedContent = true, Format = format, MaximumStringTemplateBytes = 65536 };
        await loaded.LoadFromStringAsync(await EncodeAsync(text, transport), format == TemplateFormat.Frx ? "misleading.json" : "misleading.frx", options, CancellationToken.None);
        Assert.Equal("\uFEFF合成票据", loaded.Document.Name); Assert.False(loaded.AllowScriptExecution);
        // 原始序列化字节可能带BOM；显式格式同样支持不暴露定位能力且没有文件名的流。
        using MemoryStream bytes = new(Convert.FromBase64String(await source.SaveToStringBase64Async("saved." + extension)));
        using NonSeekingStream input = new(bytes);
        await loaded.LoadAsync(input, null, options, CancellationToken.None);
        Assert.True(input.CanRead); Assert.Equal("\uFEFF合成票据", loaded.Document.Name);
    }

    /// <summary>超限、损坏、严格脚本拒绝和预取消均保留模型及冻结结果，不能通过迁移选项旁路。</summary>
    [Theory]
    [InlineData("quota")]
    [InlineData("gzip-quota")]
    [InlineData("bad-base64")]
    [InlineData("script")]
    [InlineData("cancel")]
    public async Task StringFailureKeepsPreparedResult(string mode)
    {
        using Report report = await OldAsync();
        var document = report.Document; var prepared = report.PreparedPages;
        byte[] frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        ReportLoadOptions options = Strict();
        string text = await NativeAsync();
        if (mode == "script") text = text.Replace("<Dictionary>", "<ScriptText>private int N;</ScriptText><Dictionary>", StringComparison.Ordinal);
        if (mode.Contains("quota", StringComparison.Ordinal)) options.MaximumStringTemplateBytes = 32;
        string content = mode == "bad-base64" ? "隐私不回显%%%" : await EncodeAsync(text, mode == "gzip-quota" ? "gzip" : "base64");
        using CancellationTokenSource cancellation = new(); if (mode == "cancel") cancellation.Cancel();
        if (mode == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadFromStringAsync(content, null, options, cancellation.Token));
        else
        {
            var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadFromStringAsync(content, null, options, cancellation.Token));
            Assert.DoesNotContain("隐私不回显", error.Message);
            if (mode == "script") Assert.Single(options.Diagnostics);
        }
        Assert.Same(document, report.Document); Assert.Same(prepared, report.PreparedPages);
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
    }

    /// <summary>无效选项或预取消在读流之前拒绝，坏FRX不关闭流且失败保旧；旧默认入口仍严格拒绝原生层级。</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("permissive")]
    [InlineData("cancel")]
    [InlineData("invalid")]
    [InlineData("default")]
    public async Task StreamFailuresKeepOwnershipAndState(string mode)
    {
        using Report report = await OldAsync();
        var document = report.Document; var prepared = report.PreparedPages;
        byte[] frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        using MemoryStream buffer = new(Encoding.UTF8.GetBytes(mode == "invalid" ? "<Report>" : await NativeAsync()));
        using NonSeekingStream input = new(buffer);
        using CancellationTokenSource cancellation = new(); if (mode == "cancel") cancellation.Cancel();
        ReportLoadOptions options = mode == "null" ? null! : Strict();
        if (mode == "permissive") options.RejectUnsupportedContent = false;
        if (mode == "null") await Assert.ThrowsAsync<ArgumentNullException>(() => report.LoadAsync(input, "native.frx", options, cancellation.Token));
        else if (mode == "permissive") await Assert.ThrowsAsync<ArgumentException>(() => report.LoadAsync(input, "native.frx", options, cancellation.Token));
        else if (mode == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadAsync(input, null, options, cancellation.Token));
        else if (mode == "default") await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadAsync(input, "native.frx"));
        else await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadAsync(input, "native.frx", options, cancellation.Token));
        if (mode is "null" or "permissive" or "cancel") Assert.Equal(0, buffer.Position);
        Assert.True(input.CanRead); Assert.Same(document, report.Document); Assert.Same(prepared, report.PreparedPages);
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
    }

    /// <summary>字符串入口也不能使用宽松或空选项，关闭实例不再解码正文或触碰流。</summary>
    [Fact]
    public async Task InvalidOptionsAndDisposedInstanceFailEarly()
    {
        using Report report = new();
        await Assert.ThrowsAsync<ArgumentNullException>(() => report.LoadFromStringAsync("%%%", null, (ReportLoadOptions)null!, default));
        await Assert.ThrowsAsync<ArgumentException>(() => report.LoadFromStringAsync("%%%", null, new ReportLoadOptions(), default));
        report.Dispose();
        using MemoryStream stream = new([1, 2, 3]);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.LoadAsync(stream, null, Strict(), default));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.LoadFromStringAsync("%%%", null, Strict(), default));
        Assert.Equal(0, stream.Position); Assert.True(stream.CanRead);
    }

    private static ReportLoadOptions Strict() => new() { RejectUnsupportedContent = true, ConvertBusinessObjectHierarchy = true };
    private static Task<string> NativeAsync() => File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-native-business-hierarchy.frx"));
    private static async Task<Report> OldAsync()
    {
        Report report = await Report.FromStringAsync("""{"pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[{"$type":"text","width":60,"height":6,"text":"旧快照"}]}]}]}""");
        await report.PrepareAsync(); return report;
    }
    private static async Task<string> EncodeAsync(string text, string transport)
    {
        if (transport == "text") return text;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (transport == "gzip")
        {
            using MemoryStream packed = new();
            using (GZipStream gzip = new(packed, CompressionLevel.Optimal, true)) await gzip.WriteAsync(bytes);
            bytes = packed.ToArray();
        }
        return Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks);
    }

    /// <summary>借用底层流、仅暴露读取，用于验证显式文件名无需探测或定位；Dispose不接管底层所有权。</summary>
    private sealed class NonSeekingStream(Stream source) : Stream
    {
        private bool _disposed;
        public override bool CanRead => !_disposed && source.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => source.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => source.ReadAsync(buffer, cancellationToken);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { _disposed = true; base.Dispose(disposing); }
    }
}
