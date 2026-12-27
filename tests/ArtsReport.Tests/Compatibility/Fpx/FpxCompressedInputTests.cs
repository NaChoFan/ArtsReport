using System.IO.Compression;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>压缩FPX真实加载、限额与缓存保护；自编Gzip协议夹具，不执行商业程序集或打开窗口。</summary>
public sealed class FpxCompressedInputTests
{
    private const string Xml = "<preparedreport><pages><ReportPage><DataBand Height='37.8'><TextObject Name='T' Width='302.4' Height='30.24' Text='静态[Fields.Secret]'/></DataBand></ReportPage></pages></preparedreport>";

    /// <summary>压缩承载只解一次再走原XML/布局管线，支持UTF8及带声明/BOM的UTF16。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompressedXmlUsesOriginalLayoutAndExports(bool utf16)
    {
        byte[] plain = utf16 ? Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("<?xml version='1.0' encoding='utf-16'?>" + Xml)).ToArray() : Encoding.UTF8.GetBytes(Xml);
        using MemoryStream compressed = new(await PackAsync(plain));
        using Report report = new(); await report.LoadPreparedAsync(compressed);
        Assert.True(compressed.CanRead); Assert.False(report.AllowScriptExecution);
        using MemoryStream original = new(plain); using Report expected = new(); await expected.LoadPreparedAsync(original);
        foreach (RenderFormat format in new[] { RenderFormat.Html, RenderFormat.Png, RenderFormat.Svg })
        {
            Assert.Equal((await expected.RenderPreparedAsync(format)).Content, (await report.RenderPreparedAsync(format)).Content);
        }
        foreach (RenderFormat format in new[] { RenderFormat.Pdf, RenderFormat.Csv, RenderFormat.Xlsx, RenderFormat.Docx })
            Assert.NotEmpty((await report.RenderPreparedAsync(format)).Content);
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved);
        Assert.NotEqual(0x1f, saved.ToArray()[0]); saved.Position = 0;
        using Report reopened = new(); await reopened.LoadPreparedAsync(saved);
        Assert.Equal((await report.RenderPreparedAsync(RenderFormat.Html)).Content, (await reopened.RenderPreparedAsync(RenderFormat.Html)).Content);
    }

    /// <summary>读取从当前位置开始，不定位/关闭宿主流，短分块同样可以识别完整Gzip头。</summary>
    [Fact]
    public async Task PrefixAndNonSeekableShortReadsAreSupported()
    {
        byte[] packed = await PackAsync(Encoding.UTF8.GetBytes(Xml));
        using MemoryStream prefixed = new(new byte[] { 1, 2, 3 }.Concat(packed).ToArray()); prefixed.Position = 3;
        Assert.Single((await new FpxPreparedXmlReader().ReadAsync(prefixed)).Pages); Assert.True(prefixed.CanRead);
        using ShortStream shortStream = new(packed);
        Assert.Single((await new FpxPreparedXmlReader().ReadAsync(shortStream)).Pages); Assert.False(shortStream.Closed);
    }

    /// <summary>压缩输入和解压正文分别受同一字节上限约束，不能用高压缩率绕过DOM前预算。</summary>
    [Fact]
    public async Task CompressedAndExpandedByteLimitsAreBothEnforced()
    {
        byte[] plain = Encoding.UTF8.GetBytes(Xml.Replace("静态", new string('x', 20000))), packed = await PackAsync(plain);
        Assert.True(packed.Length < 1024);
        using MemoryStream allowed = new(packed);
        Assert.Single((await new FpxPreparedXmlReader().ReadAsync(allowed, new() { MaximumBytes = plain.Length })).Pages);
        using MemoryStream tooLarge = new(packed);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(tooLarge, new() { MaximumBytes = plain.Length - 1 }));
        using MemoryStream tooPacked = new(packed);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(tooPacked, new() { MaximumBytes = packed.Length - 1 }));
        Assert.True(tooLarge.CanRead); Assert.True(tooPacked.CanRead);
    }

    /// <summary>校验、尾部、头部、递归压缩或坏XML失败时，原模板/授权/准备快照不变。</summary>
    [Theory]
    [InlineData("crc")]
    [InlineData("size")]
    [InlineData("truncated")]
    [InlineData("header")]
    [InlineData("nested")]
    [InlineData("dtd")]
    [InlineData("tail")]
    [InlineData("short")]
    [InlineData("flags")]
    public async Task BadCompressedPayloadDoesNotPublish(string mode)
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"原模板\",\"pages\":[{\"bands\":[]}]}");
        report.AllowScriptExecution = true;
        using MemoryStream valid = new(Encoding.UTF8.GetBytes(Xml)); await report.LoadPreparedAsync(valid);
        object document = report.Document, snapshot = report.PreparedPages!;
        byte[] packed = await PackAsync(Encoding.UTF8.GetBytes(Xml));
        switch (mode)
        {
            case "crc": packed[^8] ^= 1; break;
            case "size": packed[^4] ^= 1; break;
            case "truncated": packed = packed[..^4]; break;
            case "header": packed[2] = 0; break;
            case "nested": packed = await PackAsync(packed); break;
            case "dtd": packed = await PackAsync(Encoding.UTF8.GetBytes("<!DOCTYPE preparedreport [<!ENTITY x SYSTEM 'file:///must-not-read'>]><preparedreport><pages/>&x;</preparedreport>")); break;
            case "tail": packed = packed.Concat(new byte[] { 1, 2, 3 }).ToArray(); break;
            case "short": packed = packed[..10]; break;
            case "flags": packed[3] = 0xe0; break;
        }
        using MemoryStream broken = new(packed);
        await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(broken));
        Assert.Same(document, report.Document); Assert.Same(snapshot, report.PreparedPages); Assert.True(report.AllowScriptExecution); Assert.True(broken.CanRead);
    }

    /// <summary>解压不放宽XML深度/节点约束，预取消也不读取宿主流。</summary>
    [Fact]
    public async Task XmlBudgetAndCancellationRemainActive()
    {
        byte[] packed = await PackAsync(Encoding.UTF8.GetBytes(Xml));
        using MemoryStream depth = new(packed), nodes = new(packed);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(depth, new() { MaximumDepth = 2 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(nodes, new() { MaximumNodes = 2 }));
        using CancellationTokenSource canceled = new(); canceled.Cancel(); using MemoryStream before = new(packed);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FpxPreparedXmlReader().ReadAsync(before, cancellationToken: canceled.Token));
        Assert.Equal(0, before.Position); Assert.True(before.CanRead);
    }

    /// <summary>真实文件路径使用同一加载管线；失败的第二次文件加载不替换已准备页面。</summary>
    [Fact]
    public async Task FileEntryUsesCompressedReaderAndKeepsOldCacheOnLimitFailure()
    {
        string path = Path.Combine(Path.GetTempPath(), "artsreport-fpxgzip-" + Guid.NewGuid().ToString("N") + ".fpx");
        try
        {
            await File.WriteAllBytesAsync(path, await PackAsync(Encoding.UTF8.GetBytes(Xml)));
            using Report report = new(); await report.LoadPreparedAsync(path);
            object snapshot = report.PreparedPages!;
            await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(path, new() { MaximumBytes = 16 }, CancellationToken.None));
            Assert.Same(snapshot, report.PreparedPages);
            Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Png)).Content);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    /// <summary>传输包装比正文大时也不放宽输入限额；短包不能靠解压后较小逃过传输预算。</summary>
    [Fact]
    public async Task CompressedOverheadCountsAgainstInputLimit()
    {
        byte[] plain = Encoding.UTF8.GetBytes("<preparedreport><pages/></preparedreport>"), packed = await PackAsync(plain);
        Assert.True(packed.Length > plain.Length);
        using MemoryStream input = new(packed);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(input, new() { MaximumBytes = plain.Length }));
    }

    /// <summary>读取过程中的合作取消不关闭宿主流，取消后仍保留原准备结果。</summary>
    [Fact]
    public async Task CancellationDuringInputKeepsOldSnapshot()
    {
        using Report report = new(); using MemoryStream original = new(Encoding.UTF8.GetBytes(Xml)); await report.LoadPreparedAsync(original);
        object snapshot = report.PreparedPages!;
        using CancellationTokenSource during = new();
        using ShortStream input = new(await PackAsync(Encoding.UTF8.GetBytes(Xml)), during.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadPreparedAsync(input, during.Token));
        Assert.Same(snapshot, report.PreparedPages); Assert.False(input.Closed);
    }

    private static async Task<byte[]> PackAsync(byte[] plain)
    {
        using MemoryStream output = new();
        using (GZipStream gzip = new(output, CompressionLevel.Optimal, true)) await gzip.WriteAsync(plain);
        return output.ToArray();
    }

    private sealed class ShortStream(byte[] bytes, Action? afterRead = null) : Stream
    {
        private readonly MemoryStream _input = new(bytes);
        internal bool Closed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => _input.Read(buffer, offset, Math.Min(1, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ValueTask<int> result = _input.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
            afterRead?.Invoke(); return result;
        }
        protected override void Dispose(bool disposing) { Closed = true; if (disposing) _input.Dispose(); base.Dispose(disposing); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
