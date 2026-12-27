using ArtsReport.Integration;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Integration;

/// <summary>只用注入窗口适配器验证分派和位图，不创建真实桌面窗口。</summary>
public sealed class ReportPreparedWindowTests
{
    private const string Template = """
        {"name":"已准备预览","dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","width":120,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>两次准备结果显示及真实PNG生成不额外取数，也不回退普通Show。</summary>
    [Fact]
    public async Task PreparedWindowReceivesExactLayoutWithoutRequery()
    {
        PreparedWindows windows = new(); using Report report = new(windows); int reads = 0;
        await report.LoadFromStringAsync(Template);
        report.RegisterData("Items", new[] { 1 }, _ => { reads++; return new Dictionary<string, object?> { ["Name"] = "原批次" }; });
        ReportLayoutDocument layout = await report.PrepareAsync();
        report.RegisterJsonData("Items", "bad");
        await report.ShowPrepared(); await report.ShowPreparedAsync();
        Assert.Equal(1, reads); Assert.Equal(2, windows.PreparedCalls); Assert.Equal(0, windows.OrdinaryCalls);
        Assert.Same(report, windows.Report); Assert.Same(layout, windows.Layout);
    }

    /// <summary>尚未准备与准备取消后均不得调用宿主窗口。</summary>
    [Fact]
    public async Task MissingPreparedResultDoesNotReachWindow()
    {
        PreparedWindows windows = new(); using Report report = new(windows);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.ShowPreparedAsync());
        Assert.Equal(0, windows.PreparedCalls);
        await report.LoadFromStringAsync(Template); report.RegisterJsonData("Items", "[]"); await report.PrepareAsync();
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(canceled.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.ShowPrepared()); Assert.Equal(0, windows.PreparedCalls);
    }

    /// <summary>旧窗口接口不破坏原调用，但不能冒充支持准备结果或回退重查。</summary>
    [Fact]
    public async Task LegacyWindowAdapterIsNotSilentlyUsedForPreparedShow()
    {
        LegacyWindows windows = new(); using Report report = new(windows);
        await report.LoadFromStringAsync(Template); report.RegisterJsonData("Items", "[]"); await report.PrepareAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.ShowPrepared()); Assert.Equal(0, windows.OrdinaryCalls);
        await report.Show(); Assert.Equal(1, windows.OrdinaryCalls);
    }

    /// <summary>预取消不打开窗口，不丢已准备页面；释放后也不允许调用。</summary>
    [Fact]
    public async Task CancellationAndDisposalAreCheckedBeforeDispatch()
    {
        PreparedWindows windows = new(); Report report = new(windows);
        try
        {
            await report.LoadFromStringAsync(Template); report.RegisterJsonData("Items", "[]"); await report.PrepareAsync();
            using CancellationTokenSource canceled = new(); canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.ShowPreparedAsync(canceled.Token));
            Assert.True(report.IsPrepared); Assert.Equal(0, windows.PreparedCalls);
        }
        finally { report.Dispose(); }
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.ShowPreparedAsync());
    }

    private class LegacyWindows : IReportWindowService
    {
        internal int OrdinaryCalls { get; private set; }
        public Task ShowAsync(Report report, CancellationToken cancellationToken = default) { OrdinaryCalls++; return Task.CompletedTask; }
        public Task DesignAsync(Report report, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class PreparedWindows : LegacyWindows, IPreparedReportWindowService
    {
        internal int PreparedCalls { get; private set; }
        internal Report? Report { get; private set; }
        internal ReportLayoutDocument? Layout { get; private set; }
        public async Task ShowPreparedAsync(Report report, ReportLayoutDocument layout, CancellationToken cancellationToken = default)
        {
            PreparedCalls++; Report = report; Layout = layout;
            if (layout.Pages.Count == 0) return;
            byte[] png = await report.RenderPageAsync(layout, 0, cancellationToken);
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png.Take(8));
        }
    }
}
