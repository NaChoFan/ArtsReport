using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>正式FPX加载入口与生命周期；自编脱敏协议夹具，不访问UI、设备或商业程序集。</summary>
public sealed class ReportPreparedFileTests
{
    private const string Prepared = """
        <preparedreport ReportInfo.Name="导入标题"><pages><ReportPage><DataBand Height="37.8"><TextObject Name="Static" Width="302.4" Height="30.24" Text="=[Parameters.Secret] 静态单据"/></DataBand></ReportPage></pages></preparedreport>
        """;
    private const string Template = """
        {"name":"原模板","pages":[{"name":"P","bands":[{"name":"Title","kind":"ReportTitle","height":12,"components":[{"$type":"text","name":"Text","text":"模板正文","width":80,"height":10}]}]}]}
        """;

    /// <summary>全新实例无需模板即可导出七格式和单页位图；不隐式创建模板或重新Prepare。</summary>
    [Fact]
    public async Task FreshReportLoadsAndExportsWithoutTemplateOrData()
    {
        using Report report = new(); using MemoryStream stream = Input(Prepared);
        int starts = 0, finishes = 0; report.StartReport += (_, _) => starts++; report.FinishReport += (_, _) => finishes++;
        await report.LoadPreparedAsync(stream);
        Assert.True(report.IsPrepared); Assert.True(report.IsLoadPrepared); Assert.True(stream.CanRead); Assert.False(report.AllowScriptExecution);
        Assert.Throws<InvalidOperationException>(() => report.Document);
        var layout = Assert.IsType<ArtsReport.Layout.ReportLayoutDocument>(report.PreparedPages);
        foreach (var format in new[] { RenderFormat.Html, RenderFormat.Pdf, RenderFormat.Png, RenderFormat.Svg, RenderFormat.Csv, RenderFormat.Xlsx, RenderFormat.Docx })
        {
            using MemoryStream output = new(); await report.ExportAsync(format, output); Assert.True(output.Length > 0); Assert.True(output.CanWrite);
        }
        string html = await HtmlAsync(report); Assert.Contains("<title>导入标题</title>", html); Assert.Contains("=[Parameters.Secret] 静态单据", html);
        Assert.True((await report.RenderPageAsync(layout, 0)).Length > 500);
        Assert.Equal(0, starts); Assert.Equal(0, finishes); Assert.False(report.IsRunning);
    }

    /// <summary>只替换准备快照，保留模板/参数/授权与同一已初始化脚本实例，不调用数据投影和事件。</summary>
    [Fact]
    public async Task SuccessfulLoadPreservesTemplateBindingsAuthorizationAndRetainedScript()
    {
        using Report report = await CreateAsync(script: true); var model = report.Document;
        int reads = 0, starts = 0, finishes = 0;
        report.RegisterData("NeverQuery", new[] { 1 }, _ => { reads++; throw new InvalidOperationException("不应取数"); });
        report.SetParameterValue("Secret", "不能代入");
        Assert.Equal(1, report.InvokeMethod("Next", []));
        report.StartReport += (_, _) => starts++; report.FinishReport += (_, _) => finishes++;
        using MemoryStream stream = Input(Prepared); await report.LoadPreparedAsync(stream);
        Assert.Same(model, report.Document); Assert.True(report.AllowScriptExecution); Assert.Equal("不能代入", report.GetParameterValue("Secret"));
        Assert.Equal(2, report.InvokeMethod("Next", [])); Assert.Equal(0, reads); Assert.Equal(0, starts); Assert.Equal(0, finishes);
        string html = await HtmlAsync(report); Assert.Contains("=[Parameters.Secret]", html); Assert.DoesNotContain("不能代入", html); Assert.DoesNotContain("模板正文", html);
        await report.PrepareAsync(); Assert.Contains("模板正文", await HtmlAsync(report)); Assert.Equal(1, report.InvokeMethod("Next", []));
    }

    /// <summary>坏FPX、未支持组件和输入限额均保留原页对象、标题、模型及脚本字段；失败后门禁释放可再次加载。</summary>
    [Theory]
    [InlineData("xml")]
    [InlineData("component")]
    [InlineData("quota")]
    [InlineData("options")]
    public async Task FailedLoadPreservesAllExistingState(string fault)
    {
        using Report report = await CreateAsync(script: true); var before = report.PreparedPages; var model = report.Document;
        Assert.Equal(1, report.InvokeMethod("Next", [])); string oldHtml = await HtmlAsync(report);
        using MemoryStream stream = Input(fault == "xml" ? "<broken>" : fault == "component" ? Prepared.Replace("TextObject", "PictureObject", StringComparison.Ordinal) : Prepared);
        FpxReadOptions options = new(); if (fault == "quota") options.MaximumBytes = 8; if (fault == "options") options.MaximumDepth = 0;
        if (fault == "options") await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.LoadPreparedAsync(stream, options, default));
        else await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(stream, options, default));
        Assert.Same(before, report.PreparedPages); Assert.Same(model, report.Document); Assert.True(report.AllowScriptExecution);
        Assert.False(report.IsLoadPrepared);
        Assert.Equal(oldHtml, await HtmlAsync(report)); Assert.Equal(2, report.InvokeMethod("Next", [])); Assert.True(stream.CanRead);
        using MemoryStream good = Input(Prepared); await report.LoadPreparedAsync(good); Assert.NotSame(before, report.PreparedPages);
    }

    /// <summary>预取消与读取中取消不改变缓存/授权，不关闭调用方流；原实例可重用。</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task CancellationKeepsOldPreparedPages(bool precanceled, bool loadedPrepared)
    {
        using Report report = await CreateAsync();
        if (loadedPrepared) { using MemoryStream previous = Input(Prepared); await report.LoadPreparedAsync(previous); }
        var before = report.PreparedPages;
        using CancellationTokenSource cancellation = new(); using PausedInput stream = new(Prepared);
        if (precanceled) cancellation.Cancel();
        Task loading = report.LoadPreparedAsync(stream, cancellation.Token);
        if (!precanceled) { await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); cancellation.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
        Assert.Same(before, report.PreparedPages); Assert.False(stream.Closed); Assert.False(report.Aborted);
        Assert.Equal(loadedPrepared, report.IsLoadPrepared);
        using MemoryStream good = Input(Prepared); await report.LoadPreparedAsync(good); Assert.Contains("静态单据", await HtmlAsync(report));
    }

    /// <summary>挂起读取期间，拒绝清理/准备/替换/再次加载、授权/事件/脚本调用；旧缓存仍可安全读取，不发布半页。</summary>
    [Fact]
    public async Task LoadingGuardsMutatingLifecycleAndScriptReentry()
    {
        using Report report = await CreateAsync(script: true); var before = report.PreparedPages;
        using PausedInput stream = new(Prepared); Task loading = report.LoadPreparedAsync(stream);
        try
        {
            await stream.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Same(before, report.PreparedPages); Assert.Contains("模板正文", await HtmlAsync(report));
            Assert.False(report.IsLoadPrepared); // 真实读取挂起时仍属于上次模板；不能在开始读FPX时提前翻转。
            Assert.Throws<InvalidOperationException>(() => report.Clear());
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
            using MemoryStream other = Input(Prepared); await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadPreparedAsync(other)); Assert.Equal(0, other.Position);
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadPreparedAsync("not-opened.fpx"));
            using MemoryStream saveOutput = new(); await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(saveOutput)); Assert.Equal(0, saveOutput.Length);
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadContentAsync(Template, "report.json"));
            Assert.Throws<InvalidOperationException>(() => report.AllowScriptExecution = false);
            Assert.Throws<InvalidOperationException>(() => report.ScriptWaitTimeout = TimeSpan.FromSeconds(1));
            Assert.Throws<InvalidOperationException>(() => report.OnStartReport(EventArgs.Empty));
            Assert.Throws<InvalidOperationException>(() => report.OnFinishReport(EventArgs.Empty));
            Assert.Throws<InvalidOperationException>(() => report.InvokeMethod("Next", []));
            Assert.Same(before, report.PreparedPages);
        }
        finally { stream.Release.TrySetResult(); await loading; }
        Assert.True(report.IsLoadPrepared);
        Assert.Equal(1, report.InvokeMethod("Next", [])); Assert.Contains("静态单据", await HtmlAsync(report));
    }

    /// <summary>准备回调/独立事件或未等待的脚本Task存在时，不读输入，不允许加载重入。</summary>
    [Theory]
    [InlineData("prepare")]
    [InlineData("event")]
    [InlineData("task")]
    public async Task ExistingOperationsRejectPreparedLoadBeforeReading(string operation)
    {
        using Report report = await CreateAsync(script: true); using MemoryStream input = Input(Prepared);
        TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (operation == "task")
        {
            Assert.Same(completion.Task, report.InvokeMethod("Pending", [completion.Task]));
            try { await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadPreparedAsync(input)); }
            finally { completion.TrySetResult(7); }
        }
        else
        {
            Task? rejected = null; report.StartReport += (_, _) => rejected = report.LoadPreparedAsync(input);
            if (operation == "prepare") await report.PrepareAsync(); else report.OnStartReport(EventArgs.Empty);
            Assert.NotNull(rejected); await Assert.ThrowsAsync<InvalidOperationException>(() => rejected!);
            if (operation == "event") report.OnFinishReport(EventArgs.Empty);
        }
        Assert.Equal(0, input.Position); Assert.True(report.IsPrepared);
    }

    /// <summary>Dispose不关闭挂起的外部流；读取迟到成功也不允许重新发布准备页，其他实例不受影响。</summary>
    [Fact]
    public async Task DisposingDuringReadPreventsLatePublication()
    {
        using Report report = await CreateAsync(); using PausedInput input = new(Prepared); Task loading = report.LoadPreparedAsync(input);
        await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); report.Dispose(); Assert.False(input.Closed);
        input.Release.TrySetResult(); await Assert.ThrowsAsync<ObjectDisposedException>(() => loading);
        Assert.Throws<ObjectDisposedException>(() => report.PreparedPages);
        Assert.Throws<ObjectDisposedException>(() => report.IsLoadPrepared);
        using Report second = new(); using MemoryStream good = Input(Prepared); await second.LoadPreparedAsync(good); Assert.True(second.IsPrepared);
    }

    /// <summary>文件/流两入口同一结果，流从当前位置读取；缺失文件保持旧页和标题，文件句柄正确释放。</summary>
    [Fact]
    public async Task FileAndCurrentStreamPositionUseSamePipeline()
    {
        string path = Path.Combine(Path.GetTempPath(), "artsreport-fpx-" + Guid.NewGuid().ToString("N") + ".fpx");
        try
        {
            await File.WriteAllTextAsync(path, Prepared); using Report report = new();
            await report.LoadPreparedAsync(path, new FpxReadOptions(), default); string expected = await HtmlAsync(report); var before = report.PreparedPages;
            await Assert.ThrowsAsync<FileNotFoundException>(() => report.LoadPreparedAsync(path + ".missing")); Assert.Same(before, report.PreparedPages);
            using MemoryStream input = Input("!" + Prepared); input.Position = 1; await report.LoadPreparedAsync(input, default);
            Assert.Equal(expected, await HtmlAsync(report)); Assert.True(input.CanRead);
            using FileStream exclusive = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); Assert.True(exclusive.CanWrite);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    /// <summary>空准备文档也是成功快照；Clear撤销加载结果并可重用实例，预处理加载不授予脚本权限。</summary>
    [Fact]
    public async Task EmptyPreparedAndClearDoNotGrantScriptAuthorization()
    {
        using Report report = new(); using MemoryStream input = Input("<preparedreport><pages/></preparedreport>");
        await report.LoadPreparedAsync(input); Assert.True(report.IsPrepared); Assert.Empty(report.PreparedPages!.Pages);
        Assert.False(report.AllowScriptExecution); report.Clear(); Assert.False(report.IsPrepared);
        using MemoryStream next = Input(Prepared); await report.LoadPreparedAsync(next); Assert.True(report.IsPrepared); Assert.False(report.AllowScriptExecution);
    }

    /// <summary>随仓库交付的自编样例能走正式文件入口；方括号不重算，不是只有文档伪代码。</summary>
    [Fact]
    public async Task ShippedTextFixtureLoadsThroughFileApi()
    {
        string sample = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-text.fpx");
        using Report report = new(); await report.LoadPreparedAsync(sample);
        Assert.True(report.IsLoadPrepared);
        string html = await HtmlAsync(report); Assert.Contains("DEMO-0001", html); Assert.Contains("123.45", html); Assert.Contains("[Parameters.Secret]", html);
        Assert.Single(report.PreparedPages!.Pages); Assert.Equal(3, report.PreparedPages.Pages[0].Bands.Count);
    }

    /// <summary>底层I/O异常原样保留，旧缓存不变且门禁释放；不会把读取失败降级成成功空报表。</summary>
    [Fact]
    public async Task InputIoFailureKeepsSnapshotAndReleasesOperationGate()
    {
        using Report report = await CreateAsync(); var before = report.PreparedPages;
        IOException expected = new("模拟脱敏输入读取失败"); using PausedInput input = new(Prepared, expected);
        Task loading = report.LoadPreparedAsync(input);
        await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); input.Release.TrySetResult();
        IOException actual = await Assert.ThrowsAsync<IOException>(() => loading);
        Assert.Same(expected, actual); Assert.Same(before, report.PreparedPages); Assert.False(input.Closed);
        Assert.Contains("模板正文", await HtmlAsync(report));
        using MemoryStream good = Input(Prepared); await report.LoadPreparedAsync(good); Assert.Contains("静态单据", await HtmlAsync(report));
    }

    private static async Task<Report> CreateAsync(bool script = false)
    {
        Report report = await Report.FromStringAsync(Template);
        if (script) { report.Document.ScriptCode = "int count; int Next() => ++count; System.Threading.Tasks.Task<int> Pending(System.Threading.Tasks.Task<int> task) => task;"; report.AllowScriptExecution = true; }
        await report.PrepareAsync(); return report;
    }
    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));
    private static async Task<string> HtmlAsync(Report report) => Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);

    // 无阻塞等待的可控不可定位流：保证加载确实停在ReadAsync，不靠时间猜测或永久占用xUnit线程。
    private sealed class PausedInput(string xml, IOException? failure = null) : Stream
    {
        private readonly MemoryStream _inner = Input(xml);
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Closed { get; private set; }
        public override bool CanRead => !Closed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken);
            if (failure is not null) throw failure;
            return await _inner.ReadAsync(buffer, cancellationToken);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) { Closed = true; _inner.Dispose(); } base.Dispose(disposing); }
    }
}
