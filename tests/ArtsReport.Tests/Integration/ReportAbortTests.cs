using ArtsReport.Tests.Fixtures;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>准备执行中止的协作取消/重入回归，不创建窗口或访问设备。</summary>
public sealed class ReportAbortTests
{
    private const string Template = """
        {"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","width":100,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>闲置Abort设置标志但不破坏已完成的快照；新准备与Clear各自重置。</summary>
    [Fact]
    public async Task IdleAbortAndResetAreDeterministic()
    {
        using Report report = await CreateAsync(); Assert.False(report.Aborted);
        report.RegisterJsonData("Items", "[]"); await report.PrepareAsync();
        report.Abort(); Assert.True(report.Aborted); Assert.True(report.IsPrepared);
        await report.PrepareAsync(); Assert.False(report.Aborted);
        report.Abort(); report.Clear(); Assert.False(report.Aborted); Assert.False(report.IsPrepared);
    }

    /// <summary>业务投影里请求Abort会在取消检查点停止，不发布半成品/旧结果；随后可重新准备。</summary>
    [Fact]
    public async Task AbortDuringProjectionInvalidatesPreparedResult()
    {
        using Report report = await CreateAsync(); report.RegisterJsonData("Items", "[]"); await report.PrepareAsync();
        report.RegisterData("Items", new[] { "中止" }, name => { report.Abort(); return new Dictionary<string, object?> { ["Name"] = name }; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(true));
        Assert.True(report.Aborted); Assert.False(report.IsPrepared); Assert.Null(report.PreparedPages);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.RenderPreparedAsync(RenderFormat.Html));
        report.RegisterJsonData("Items", "[]"); await report.PrepareAsync(); Assert.False(report.Aborted);
    }

    /// <summary>跨线程Abort只发出请求，不强杀阻塞投影；Clear必须等执行完全结束。</summary>
    [Fact]
    public async Task CrossThreadAbortAndClearGuardAreSafe()
    {
        using Report report = await CreateAsync();
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new(false);
        report.RegisterData("Items", new[] { 1 }, _ =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("测试释放信号超时。");
            return new Dictionary<string, object?> { ["Name"] = "商品" };
        });
        // 投影故意同步等待信号，使用专用线程，避免完整并行回归耗尽线程池后测试控制端迟迟得不到调度。
        Task operation = Task.Factory.StartNew(() => report.PrepareAsync(), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        await ConcurrentTestControl.RunAsync(entered, release, () =>
        {
            Assert.False(operation.IsCompleted);
            Assert.Throws<InvalidOperationException>(() => report.Clear());
            report.Abort(); Assert.True(report.Aborted);
            return Task.CompletedTask;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(10)));
        report.Clear(); Assert.False(report.Aborted); Assert.False(report.IsPrepared);
    }

    /// <summary>同一实例二次准备明确拒绝，不覆盖正在执行的令牌或破坏其成功结果。</summary>
    [Fact]
    public async Task ConcurrentPreparationDoesNotReplaceActiveOperation()
    {
        using Report report = await CreateAsync();
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new(false);
        report.RegisterData("Items", new[] { 1 }, _ =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("测试释放信号超时。");
            return new Dictionary<string, object?> { ["Name"] = "有效结果" };
        });
        // 不让受测的阻塞投影占用共享线程池；否则控制端可能在10秒后才恢复，误测成两次顺序准备。
        Task operation = Task.Factory.StartNew(() => report.PrepareAsync(), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        await ConcurrentTestControl.RunAsync(entered, release, async () =>
        {
            Assert.False(operation.IsCompleted); // 断言第二次调用发生时，第一操作确实仍在运行。
            await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
        });
        await operation.WaitAsync(TimeSpan.FromSeconds(10)); Assert.True(report.IsPrepared); Assert.False(report.Aborted);
        await report.PrepareAsync(); Assert.True(report.IsPrepared);
    }

    /// <summary>外部取消标记为中止；普通解析错误不伪装成中止，释放实例不能再操作。</summary>
    [Fact]
    public async Task ExternalCancellationAndFailureHaveDistinctStatus()
    {
        Report report = await CreateAsync();
        try
        {
            report.RegisterJsonData("Items", "[]"); using CancellationTokenSource canceled = new(); canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(canceled.Token)); Assert.True(report.Aborted);
            report.RegisterJsonData("Items", "bad"); await Assert.ThrowsAnyAsync<Exception>(() => report.PrepareAsync());
            Assert.False(report.Aborted); Assert.False(report.IsPrepared);
        }
        finally { report.Dispose(); }
        Assert.Throws<ObjectDisposedException>(() => report.Abort());
    }

    /// <summary>执行过程中释放实例会请求取消，不允许把已释放实例的半成品发布给调用方。</summary>
    [Fact]
    public async Task DisposalDuringPreparationRequestsCancellation()
    {
        using Report report = await CreateAsync();
        report.RegisterData("Items", new[] { 1 }, _ => { report.Dispose(); return new Dictionary<string, object?> { ["Name"] = "不得发布" }; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.ShowPrepared());
    }

    private static async Task<Report> CreateAsync() => await Report.FromStringAsync(Template);
}
