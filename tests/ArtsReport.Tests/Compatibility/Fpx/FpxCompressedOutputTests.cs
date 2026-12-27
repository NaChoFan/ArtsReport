using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>压缩准备保存的真实读回、所有权和失败保护，不访问设备、窗口或真实业务数据。</summary>
public sealed class FpxCompressedOutputTests
{
    private const string Template = """
        {"name":"挂号离线样例","pages":[{"width":80,"height":100,"bands":[{"kind":"Data","height":20,"components":[{"$type":"text","text":"准备结果 保存不执行脚本","width":60,"height":10}]}]}]}
        """;

    /// <summary>压缩和未压缩消费同一准备快照，正式自动加载和标准Gzip解码均保持XML/HTML，选项不泄漏到旧调用。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoundTripPreservesSnapshotAndDefault(bool compress)
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream plain = new(); await report.SavePreparedAsync(plain);
        string expected = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        using MemoryStream output = new(); output.WriteByte(42);
        await report.SavePreparedAsync(output, new FpxWriteOptions { Compress = compress }, default);
        Assert.True(output.CanWrite); Assert.Equal(42, output.ToArray()[0]); Assert.Same(snapshot, report.PreparedPages);
        byte[] payload = output.ToArray()[1..];
        if (compress)
        {
            Assert.Equal(new byte[] { 0x1f, 0x8b }, payload[..2]);
            using MemoryStream source = new(payload); using GZipStream gzip = new(source, CompressionMode.Decompress);
            using MemoryStream unpacked = new(); await gzip.CopyToAsync(unpacked);
            Assert.Equal(plain.ToArray(), unpacked.ToArray());
        }
        else Assert.Equal(plain.ToArray(), payload);
        output.Position = 1; using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.Equal(expected, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Html)).Content));
        using MemoryStream next = new(); await report.SavePreparedAsync(next);
        Assert.Equal(plain.ToArray(), next.ToArray());
        next.Position = 0;
        Assert.Equal("preparedreport", XDocument.Load(next).Root!.Name.LocalName);
    }

    /// <summary>预取消、未准备和不支持布局不能污染宿主流；失败后同一实例仍可正常保存。</summary>
    [Fact]
    public async Task ValidationAndCancellationProtectOutput()
    {
        using Report report = await Report.FromStringAsync(Template);
        using MemoryStream output = new(); output.WriteByte(77);
        FpxWriteOptions options = new() { Compress = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(output, options, default));
        await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SavePreparedAsync(output, options, canceled.Token));
        Assert.Equal(new byte[] { 77 }, output.ToArray()); Assert.Same(snapshot, report.PreparedPages);
        var component = snapshot!.Pages[0].Bands[0].Components[0]; string kind = component.ComponentKind;
        component.ComponentKind = "Unsupported";
        await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(output, options, default));
        Assert.Equal(new byte[] { 77 }, output.ToArray()); component.ComponentKind = kind;
        await report.SavePreparedAsync(output, options, default); Assert.True(output.Length > 1);
    }

    /// <summary>文件保存依然原子替换；预取消保留旧字节，成功后可由正式文件入口加载且无遗留临时文件。</summary>
    [Fact]
    public async Task FileCommitKeepsExistingUntilSuccess()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ArtsReport.FpxOutput-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory); string path = Path.Combine(directory, "snapshot.fpx");
        await File.WriteAllTextAsync(path, "old synthetic file");
        using Report report = await Report.FromStringAsync(Template); await report.PrepareAsync();
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SavePreparedAsync(path, new() { Compress = true }, canceled.Token));
        Assert.Equal("old synthetic file", await File.ReadAllTextAsync(path));
        await report.SavePreparedAsync(path, new() { Compress = true }, default);
        using Report loaded = new(); await loaded.LoadPreparedAsync(path); Assert.True(loaded.IsPrepared);
        Assert.Single(Directory.GetFiles(directory));
    }
}
