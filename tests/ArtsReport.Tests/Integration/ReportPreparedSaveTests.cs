using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>准备文件保存真实闭环、默认状态/类型元数据与I/O保护；不访问UI/设备或业务系统。</summary>
public sealed class ReportPreparedSaveTests
{
    private const string Template = """
        {"name":"准备快照","dataSources":[{"name":"S","kind":"Object"}],"pages":[{"name":"P","bands":[{"name":"Rows","kind":"Data","height":20,"dataSourceName":"S","components":[{"$type":"text","name":"Value","expression":"[Fields.Amount]","width":80,"height":10}]}]}]}
        """;

    /// <summary>保存当前已准备内容，模板/脚本/连接不入包；新实例加载后HTML和类型/精度/默认状态保持，不重查业务数据。</summary>
    [Fact]
    public async Task SaveLoadRoundTripKeepsPreparedContentAndTypedMetadata()
    {
        using Report report = await Report.FromStringAsync(Template); int reads = 0; bool forbidden = false;
        report.RegisterData("S", new[] { 1 }, _ => { if (forbidden) throw new InvalidOperationException("不允许重查"); reads++; return new Dictionary<string, object?> { ["Amount"] = 37.5m }; });
        report.Document.ScriptCode = "绝不保存的脚本正文"; await report.PrepareAsync(); forbidden = true;
        var page = report.PreparedPages!.Pages[0]; page.PageNumber = 7; page.LogicalPageNumber = 2;
        var component = page.Bands[0].Components[0]; var text = Assert.IsType<TextLayoutContent>(component.Content);
        component.Bold = true; component.Italic = true; component.CanBreak = true; component.GrowToBottom = true; component.FormatString = "#,##0.00";
        text.DateTimeValue = new DateTime(2026, 10, 26, 1, 2, 3, DateTimeKind.Utc).AddTicks(12345);
        text.TimeSpanValue = TimeSpan.FromTicks(-123456789012345); text.UseFontMetricsLineHeight = true; text.LineHeight = 1.23456789; text.FixedLineHeight = 3.141592653589793;
        var original = report.PreparedPages; string expected = await HtmlAsync(report);
        using MemoryStream output = new(); output.WriteByte(42); await report.SavePreparedAsync(output);
        Assert.True(output.CanWrite); Assert.Equal(42, output.ToArray()[0]); Assert.Same(original, report.PreparedPages); Assert.Equal(1, reads);
        string xml = Encoding.UTF8.GetString(output.ToArray()[1..]);
        using MemoryStream xmlBytes = new(output.ToArray()[1..]); var root = XDocument.Load(xmlBytes).Root!;
        Assert.Equal("preparedreport", root.Name.LocalName); Assert.NotNull(root.Element("pages")); Assert.Empty(root.Element("sourcepages")!.Elements());
        Assert.DoesNotContain("绝不保存的脚本正文", xml); Assert.DoesNotContain("DataSource", xml); Assert.DoesNotContain("BusinessObjectDataSource", xml);
        Assert.Contains("style=Bold, Italic", xml);
        output.Position = 1; using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.False(loaded.AllowScriptExecution); Assert.Equal(expected, await HtmlAsync(loaded));
        var restoredPage = loaded.PreparedPages!.Pages[0]; Assert.Equal(7, restoredPage.PageNumber); Assert.Equal(2, restoredPage.LogicalPageNumber);
        var restored = restoredPage.Bands[0].Components[0]; var value = Assert.IsType<TextLayoutContent>(restored.Content);
        Assert.Null(restored.FontFamily); Assert.Null(restored.FontSize); Assert.Null(restored.Foreground); Assert.Null(value.Padding);
        Assert.True(restored.Bold); Assert.True(restored.Italic); Assert.True(restored.CanBreak); Assert.True(restored.GrowToBottom);
        Assert.Equal(component.FormatString, restored.FormatString); Assert.Equal(text.NumericValue, value.NumericValue);
        Assert.Equal(text.DateTimeValue, value.DateTimeValue); Assert.Equal(text.DateTimeValue.Value.Kind, value.DateTimeValue!.Value.Kind); Assert.Equal(text.TimeSpanValue, value.TimeSpanValue);
        Assert.Equal(text.LineHeight, value.LineHeight); Assert.Equal(text.FixedLineHeight, value.FixedLineHeight); Assert.Equal(text.PreserveText, value.PreserveText); Assert.True(value.UseFontMetricsLineHeight);
        foreach (RenderFormat format in new[] { RenderFormat.Pdf, RenderFormat.Png, RenderFormat.Xlsx, RenderFormat.Docx, RenderFormat.Csv, RenderFormat.Svg })
            Assert.NotEmpty((await loaded.RenderPreparedAsync(format)).Content);
    }

    /// <summary>原生自编夹具加载后保存/重开，当前准备页编辑和边距折算保持，第二次序列化稳定。</summary>
    [Fact]
    public async Task LoadedNativeTextCanBeEditedSavedAndReopened()
    {
        using Report report = new(); await report.LoadPreparedAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-text.fpx"));
        var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; component.FontSize = 12.345678901; component.Bounds = component.Bounds with { Left = 13.123456789 };
        Assert.IsType<TextLayoutContent>(component.Content).Text = "=[Literal] 已编辑";
        string expected = await HtmlAsync(report); using MemoryStream first = new(); await report.SavePreparedAsync(first); first.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(first); Assert.Equal(expected, await HtmlAsync(loaded));
        Assert.Equal(component.FontSize, loaded.PreparedPages!.Pages[0].Bands[0].Components[0].FontSize);
        using MemoryStream second = new(); await loaded.SavePreparedAsync(second);
        using MemoryStream firstXml = new(first.ToArray()); using MemoryStream secondXml = new(second.ToArray());
        Assert.True(XNode.DeepEquals(XDocument.Load(firstXml), XDocument.Load(secondXml)));
    }

    /// <summary>未准备、预取消或不支持组件不会向输出流写入；失败后门禁恢复且旧缓存不变。</summary>
    [Theory]
    [InlineData("unprepared")]
    [InlineData("cancel")]
    [InlineData("component")]
    public async Task RejectedSaveDoesNotTouchOutput(string failure)
    {
        using Report report = new();
        if (failure != "unprepared") await report.LoadPreparedAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-text.fpx"));
        var before = report.PreparedPages; using MemoryStream output = new(); output.WriteByte(42);
        using CancellationTokenSource token = new();
        if (failure == "cancel") token.Cancel();
        if (failure == "component") report.PreparedPages!.Pages[0].Bands[0].Components[0].ComponentKind = "PictureObject";
        if (failure == "unprepared") await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(output));
        else if (failure == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SavePreparedAsync(output, token.Token));
        else await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(output));
        Assert.Equal(new byte[] { 42 }, output.ToArray()); Assert.True(output.CanWrite); Assert.Same(before, report.PreparedPages);
        report.Clear(); Assert.False(report.IsPrepared);
    }

    /// <summary>文件保存验证完才替换旧内容；取消/格式失败保留旧文件，不残留本次pending文件。</summary>
    [Fact]
    public async Task FileCommitProtectsExistingFileAndProducesLoadableFpx()
    {
        string directory = Path.Combine(Path.GetTempPath(), "artsreport-prepared-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "result.fpx");
        try
        {
            await File.WriteAllTextAsync(path, "keep"); using Report report = new();
            await report.LoadPreparedAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-text.fpx"));
            using CancellationTokenSource token = new(); token.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SavePreparedAsync(path, token.Token));
            Assert.Equal("keep", await File.ReadAllTextAsync(path));
            var component = report.PreparedPages!.Pages[0].Bands[0].Components[0]; string kind = component.ComponentKind; component.ComponentKind = "Unsupported";
            await Assert.ThrowsAsync<InvalidDataException>(() => report.SavePreparedAsync(path)); Assert.Equal("keep", await File.ReadAllTextAsync(path)); component.ComponentKind = kind;
            await report.SavePreparedAsync(path); using Report loaded = new(); await loaded.LoadPreparedAsync(path); Assert.Equal(await HtmlAsync(report), await HtmlAsync(loaded));
            Assert.Empty(Directory.GetFiles(directory, "*.pending"));
        }
        finally { if (File.Exists(path)) File.Delete(path); Directory.Delete(directory); }
    }

    /// <summary>写入暂停期间拒绝状态重入，取消/底层异常不关流、不清缓存并释放门禁；允许明确的流部分写入。</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task StreamWriteFailureOrCancellationReleasesGate(bool cancel, bool compress)
    {
        using Report report = new(); await report.LoadPreparedAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-text.fpx"));
        var before = report.PreparedPages; using PausedOutput output = new(cancel ? null : new IOException("模拟写失败")); using CancellationTokenSource token = new();
        Task saving = report.SavePreparedAsync(output, new FpxWriteOptions { Compress = compress }, token.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.Throws<InvalidOperationException>(() => report.Clear()); await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
            using MemoryStream another = new(); await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(another));
            using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages/></preparedreport>")); await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadPreparedAsync(input));
            Assert.True(report.IsPrepared);
        }
        finally { if (cancel) token.Cancel(); output.Release.TrySetResult(); }
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving); else await Assert.ThrowsAsync<IOException>(() => saving);
        Assert.False(output.Closed); Assert.Same(before, report.PreparedPages); using MemoryStream good = new(); await report.SavePreparedAsync(good); Assert.True(good.Length > 0);
    }

    /// <summary>加载查看允许保留未映射元数据，但保存不能静默丢弃目录/资源/未知信息；追加也必须保留此拒绝资格。</summary>
    [Theory]
    [InlineData("future")]
    [InlineData("bookmarks")]
    [InlineData("outline")]
    [InlineData("blobstore")]
    [InlineData("plugin")]
    public async Task UnmappedMetadataRejectsLossySaveAndSurvivesAppend(string kind)
    {
        string extra = kind == "future" ? "" : $"<{kind}><item/></{kind}>";
        string attribute = kind == "future" ? "ReportInfo.FutureExtension='keep-unknown'" : "";
        using Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes($"<preparedreport {attribute}><pages/></preparedreport>".Replace("</preparedreport>", extra + "</preparedreport>", StringComparison.Ordinal)));
        await report.LoadPreparedAsync(input); using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray());
        await report.LoadFromStringAsync(Template); report.RegisterJsonData("S", "[{\"Amount\":37.5}]"); await report.PrepareAsync(true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray());
        await report.PrepareAsync(false); await report.SavePreparedAsync(output); Assert.True(output.Length > 1);
    }

    /// <summary>空准备文档可保存；零页不等于没有准备，重开仍是成功空快照。</summary>
    [Fact]
    public async Task EmptyPreparedSnapshotRoundTrips()
    {
        using Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages/></preparedreport>")); await report.LoadPreparedAsync(input);
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0; using Report loaded = new(); await loaded.LoadPreparedAsync(output);
        Assert.True(loaded.IsPrepared); Assert.Empty(loaded.PreparedPages!.Pages);
    }

    /// <summary>Dispose不能撤回已开始的外部流I/O，也不替调用方关流；保存只消费快照，不在关闭后重建缓存。</summary>
    [Fact]
    public async Task DisposingWhileWritingDoesNotOwnOrRollbackExternalStream()
    {
        using Report report = new(); await report.LoadPreparedAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-text.fpx"));
        using PausedOutput output = new(null); Task saving = report.SavePreparedAsync(output); await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        report.Dispose(); output.Release.TrySetResult(); await saving;
        Assert.False(output.Closed); Assert.True(output.BytesWritten > 0); Assert.Throws<ObjectDisposedException>(() => report.PreparedPages);
    }

    private static async Task<string> HtmlAsync(Report report) => Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);

    // 写流只由测试拥有；同时覆盖两种异步写入口，不依赖MemoryStream.CopyToAsync选择哪一种重载。
    private sealed class PausedOutput(IOException? failure) : Stream
    {
        private readonly MemoryStream _inner = new();
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Closed { get; private set; }
        internal long BytesWritten => _inner.Length;
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => !Closed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        { Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken); if (failure is not null) { _inner.WriteByte(42); throw failure; } await _inner.WriteAsync(buffer, cancellationToken); }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) { Closed = true; _inner.Dispose(); } base.Dispose(disposing); }
    }
}
