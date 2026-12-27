using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>后台验证重新取数与预览通知的完整事务，不创建窗口或发现/提交设备任务。</summary>
public sealed class ReportRefreshTests
{
    private const string Template = """
        {"name":"刷新测试","dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Text","width":120,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>纯后台刷新重查一次、替换而非追加；后续准备导出不再次查询。</summary>
    [Fact]
    public async Task HeadlessRefreshRebuildsCurrentBindingsWithoutAppend()
    {
        using Report report = await CreateAsync(); int reads = 0, starts = 0, finishes = 0;
        report.RegisterData("Items", new[] { "第一批" }, value => { reads++; return new Dictionary<string, object?> { ["Name"] = value }; });
        report.StartReport += (_, _) => starts++; report.FinishReport += (_, _) => finishes++;
        var first = await report.PrepareAsync();
        report.RegisterData("Items", new[] { "第二批" }, value => { reads++; return new Dictionary<string, object?> { ["Name"] = value }; });
        var next = await report.RefreshAsync();
        Assert.NotSame(first, next); Assert.Single(next.Pages); Assert.Equal(2, reads);
        Assert.Equal(2, starts); Assert.Equal(2, finishes); Assert.False(report.NeedRefresh);
        string html = await HtmlAsync(report); Assert.Contains("第二批", html); Assert.DoesNotContain("第一批", html); Assert.Equal(2, reads);
    }

    /// <summary>窗口只消费精确新布局；不回退Show，不再Prepare，标志在实际通知完成后才消费。</summary>
    [Fact]
    public async Task SupportedWindowReceivesOneCommittedLayout()
    {
        RefreshWindows windows = new(); using Report report = await CreateAsync(windows);
        windows.OnRefresh = (current, layout, token) =>
        {
            Assert.Same(report, current); Assert.Same(report.PreparedPages, layout); Assert.True(report.NeedRefresh);
            return Task.CompletedTask;
        };
        var result = await report.RefreshAsync();
        Assert.Same(result, windows.Layout); Assert.Equal(1, windows.RefreshCalls);
        Assert.Equal(0, windows.ShowCalls); Assert.False(report.NeedRefresh);
    }

    /// <summary>旧窗口即使支持准备预览也不能冒充原位刷新；取数前拒绝且保留原缓存/标志。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnsupportedWindowFailsBeforeAnyQuery(bool preparedOnly)
    {
        using Report report = await CreateAsync(preparedOnly ? new PreparedOnlyWindows() : new LegacyWindows());
        var old = await report.PrepareAsync(); int reads = 0;
        report.RegisterData("Items", new[] { 1 }, _ => { reads++; throw new InvalidOperationException("不应取数"); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.RefreshAsync());
        Assert.Same(old, report.PreparedPages); Assert.False(report.NeedRefresh); Assert.Equal(0, reads);
    }

    /// <summary>FPX不恢复模板，不能用历史静态页假装完成真实数据刷新。</summary>
    [Fact]
    public async Task PreparedOnlyReportRejectsRefreshWithoutLosingHistory()
    {
        using Report source = await CreateAsync(); await source.PrepareAsync();
        using MemoryStream bytes = new(); await source.SavePreparedAsync(bytes); bytes.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(bytes); var before = report.PreparedPages;
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.RefreshAsync());
        Assert.True(report.IsLoadPrepared); Assert.Same(before, report.PreparedPages); Assert.False(report.NeedRefresh);
    }

    /// <summary>标志只是请求，不隐式取数；普通Prepare不确认预览更新，成功加载或Clear重置。</summary>
    [Fact]
    public async Task ExplicitFlagIsNotImplicitQueryOrPreparedState()
    {
        using Report report = await CreateAsync();
        report.NeedRefresh = true; Assert.False(report.IsPrepared);
        await report.PrepareAsync(); Assert.True(report.NeedRefresh);
        await report.LoadFromStringAsync(Template); Assert.False(report.NeedRefresh);
        report.NeedRefresh = true;
        await Assert.ThrowsAnyAsync<Exception>(() => report.LoadFromStringAsync("bad")); Assert.True(report.NeedRefresh);
        report.Clear(); Assert.False(report.NeedRefresh);
    }

    /// <summary>数据或结束事件失败不通知窗口、清掉旧页且保留重试标志；失败后同实例可再次使用。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationFailureCannotPublishOldPages(bool finishFailure)
    {
        RefreshWindows windows = new(); using Report report = await CreateAsync(windows); await report.PrepareAsync();
        EventHandler handler = (_, _) => throw new InvalidOperationException("合成结束失败");
        if (finishFailure) report.FinishReport += handler; else report.RegisterJsonData("Items", "bad");
        await Assert.ThrowsAnyAsync<Exception>(() => report.RefreshAsync());
        Assert.False(report.IsPrepared); Assert.True(report.NeedRefresh); Assert.Equal(0, windows.RefreshCalls);
        if (finishFailure) report.FinishReport -= handler; else report.RegisterJsonData("Items", """[{"Name":"恢复"}]""");
        await report.RefreshAsync(); Assert.True(report.IsPrepared); Assert.False(report.NeedRefresh);
    }

    /// <summary>窗口替换失败不伪报整次刷新成功；新缓存仍有效，重试门禁已释放。</summary>
    [Fact]
    public async Task WindowFailurePreservesNewCacheButRequiresRetry()
    {
        RefreshWindows windows = new() { OnRefresh = (_, _, _) => throw new IOException("合成窗口失败") };
        using Report report = await CreateAsync(windows);
        await Assert.ThrowsAsync<IOException>(() => report.RefreshAsync());
        Assert.True(report.IsPrepared); Assert.True(report.NeedRefresh);
        Assert.Contains("默认批次", await HtmlAsync(report));
        windows.OnRefresh = null; await report.RefreshAsync(); Assert.False(report.NeedRefresh);
    }

    /// <summary>预取消不动旧快照；进入实际准备后取消遵循清缓存/Aborted契约，不通知窗口。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDistinguishesPreflightAndStartedWork(bool started)
    {
        RefreshWindows windows = new(); using Report report = await CreateAsync(windows); var before = await report.PrepareAsync();
        using CancellationTokenSource cancellation = new();
        if (started) report.StartReport += (_, _) => cancellation.Cancel(); else cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.RefreshAsync(cancellation.Token));
        Assert.Equal(started, report.NeedRefresh); Assert.Equal(!started, report.IsPrepared);
        if (!started) Assert.Same(before, report.PreparedPages);
        Assert.Equal(started, report.Aborted); Assert.Equal(0, windows.RefreshCalls);
    }

    /// <summary>在真实异步窗口通知尚未结束时，后来的请求不被消费；不使用睡眠猜测竞态。</summary>
    [Fact]
    public async Task LaterRequestSurvivesAwaitAndLifecycleMutationIsGuarded()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RefreshWindows windows = new() { OnRefresh = async (_, _, token) => { entered.TrySetResult(); await release.Task.WaitAsync(token); } };
        using Report report = await CreateAsync(windows); Task operation = report.RefreshAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); report.NeedRefresh = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.RefreshAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
            Assert.Throws<InvalidOperationException>(() => report.Clear());
            Assert.Throws<InvalidOperationException>(() => report.MaxPages = 1);
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.LoadFromStringAsync(Template));
            Assert.Contains("默认批次", await HtmlAsync(report));
        }
        finally { release.TrySetResult(); await operation; }
        Assert.True(report.NeedRefresh); windows.OnRefresh = null;
        await report.RefreshAsync(); Assert.False(report.NeedRefresh);
    }

    /// <summary>Finish新请求同样保留；持续页数限制仍走统一布局管线。</summary>
    [Fact]
    public async Task FinishRequestAndMaxPagesAreRespected()
    {
        using Report report = await CreateAsync(); report.MaxPages = 1;
        report.FinishReport += (_, _) => report.NeedRefresh = true;
        Assert.Single((await report.RefreshAsync()).Pages); Assert.True(report.NeedRefresh); Assert.Equal(1, report.MaxPages);
    }

    /// <summary>宿主提交成功后迟到取消不改写成功；通知未完成的取消则保留新缓存和失败标志。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAtWindowBoundaryHasExplicitCommitRule(bool committed)
    {
        using CancellationTokenSource cancel = new();
        RefreshWindows windows = new() { OnRefresh = (_, _, token) => { cancel.Cancel(); if (!committed) token.ThrowIfCancellationRequested(); return Task.CompletedTask; } };
        using Report report = await CreateAsync(windows);
        if (committed) await report.RefreshAsync(cancel.Token);
        else await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.RefreshAsync(cancel.Token));
        Assert.True(report.IsPrepared); Assert.Equal(!committed, report.NeedRefresh);
    }

    /// <summary>Dispose阻止通知后迟到宣称成功，释放后状态读写拒绝；其他实例不受门禁影响。</summary>
    [Fact]
    public async Task DisposalDuringWindowNotificationCannotResurrectResult()
    {
        RefreshWindows windows = new() { OnRefresh = (report, _, _) => { report.Dispose(); return Task.CompletedTask; } };
        using Report report = await CreateAsync(windows);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.RefreshAsync());
        Assert.Throws<ObjectDisposedException>(() => report.NeedRefresh);
        Assert.Throws<ObjectDisposedException>(() => report.NeedRefresh = true);
        using Report other = await CreateAsync(); await other.RefreshAsync(); Assert.False(other.NeedRefresh);
    }

    /// <summary>可信脚本只标记请求，不重入准备；方法返回后捕获的桥不能越权读取或更改标志。</summary>
    [Fact]
    public async Task ScriptRequestUsesExpiringHostScope()
    {
        using Report report = await CreateAsync();
        report.Document.ScriptCode = "void Request() { Report.NeedRefresh = true; } bool Read() => Report.NeedRefresh; object Capture() => Report;";
        report.AllowScriptExecution = true; await report.PrepareAsync();
        Assert.False(report.NeedRefresh); report.InvokeMethod("Request", []);
        Assert.True(report.NeedRefresh); Assert.Equal(true, report.InvokeMethod("Read", []));
        IReportScriptHost captured = Assert.IsAssignableFrom<IReportScriptHost>(report.InvokeMethod("Capture", []));
        Assert.Throws<InvalidOperationException>(() => captured.NeedRefresh);
        Assert.Throws<InvalidOperationException>(() => captured.NeedRefresh = false);
        await report.RefreshAsync(); Assert.False(report.NeedRefresh);
    }

    private static async Task<Report> CreateAsync(IReportWindowService? windows = null)
    {
        Report report = new(windows); await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", """[{"Name":"默认批次"}]"""); return report;
    }
    private static async Task<string> HtmlAsync(Report report) => Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
    private class LegacyWindows : IReportWindowService
    {
        internal int ShowCalls { get; private set; }
        public Task ShowAsync(Report report, CancellationToken cancellationToken = default) { ShowCalls++; return Task.CompletedTask; }
        public Task DesignAsync(Report report, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private class PreparedOnlyWindows : LegacyWindows, IPreparedReportWindowService
    { public Task ShowPreparedAsync(Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default) { throw new InvalidOperationException("不能回退此入口"); } }
    private sealed class RefreshWindows : PreparedOnlyWindows, IRefreshableReportWindowService
    {
        internal int RefreshCalls { get; private set; }
        internal ReportLayoutDocument? Layout { get; private set; }
        internal Func<Report, ReportLayoutDocument, CancellationToken, Task>? OnRefresh { get; set; }
        public Task RefreshPreparedAsync(Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
        { RefreshCalls++; Layout = layout; return OnRefresh?.Invoke(report, layout, cancellationToken) ?? Task.CompletedTask; }
    }
}
