using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>业务宿主生命周期事件回归，仅渲染内存数据，不打开窗口或提交打印。</summary>
public sealed class ReportEventTests
{
    private const string Template = """
        {"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","width":100,"height":10,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>开始事件可绑定数据，结束能访问成功快照，直接导出不重复触发生命周期。</summary>
    [Fact]
    public async Task EventsBindDataAndObservePublishedResult()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json");
        List<string> calls = [];
        report.StartReport += (sender, _) =>
        {
            Assert.Same(report, sender); Assert.False(report.IsPrepared); calls.Add("start");
            report.RegisterJsonData("Items", "[{\"Name\":\"事件数据\"}]");
        };
        report.FinishReport += (sender, _) => { Assert.Same(report, sender); Assert.True(report.IsPrepared); calls.Add("finish"); };
        await report.PrepareAsync();
        var html = await report.RenderPreparedAsync(RenderFormat.Html);
        Assert.Contains("事件数据", System.Text.Encoding.UTF8.GetString(html.Content));
        Assert.Equal(new[] { "start", "finish" }, calls);
        await report.PrepareAsync(true); Assert.Equal(4, calls.Count);
    }

    /// <summary>开始失败仍结束一次，原异常保留且下一次准备可恢复。</summary>
    [Fact]
    public async Task StartFailureStillFinishesAndAllowsRetry()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json");
        InvalidOperationException original = new("开始失败"); int finished = 0;
        EventHandler failing = (_, _) => throw original;
        report.StartReport += failing;
        EventHandler ending = (_, _) => { Assert.False(report.IsPrepared); finished++; };
        report.FinishReport += ending;
        Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync()));
        Assert.Equal(1, finished); Assert.False(report.Aborted);
        report.StartReport -= failing; report.RegisterJsonData("Items", "[]");
        report.FinishReport -= ending;
        await report.PrepareAsync(); Assert.True(report.IsPrepared);
    }

    /// <summary>数据错误和所有结束订阅者错误均保留，后续清理订阅者不会被跳过。</summary>
    [Fact]
    public async Task CleanupErrorsDoNotMaskPrimaryOrSkipSubscribers()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json");
        Exception primary = new InvalidOperationException("主错误");
        Exception cleanup = new ArgumentException("清理错误"); int tail = 0;
        report.StartReport += (_, _) => throw primary;
        report.FinishReport += (_, _) => throw cleanup;
        report.FinishReport += (_, _) => tail++;
        AggregateException result = await Assert.ThrowsAsync<AggregateException>(() => report.PrepareAsync());
        Assert.Equal(new[] { primary, cleanup }, result.InnerExceptions); Assert.Equal(1, tail); Assert.False(report.IsPrepared);
    }

    /// <summary>成功后的结束事件失败不发布可消费结果，也不二次触发事件。</summary>
    [Fact]
    public async Task FinishFailureInvalidatesSnapshotExactlyOnce()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json");
        report.RegisterJsonData("Items", "[]"); int count = 0;
        report.FinishReport += (_, _) => { count++; Assert.True(report.IsPrepared); throw new InvalidOperationException("结束失败"); };
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync());
        Assert.Equal(1, count); Assert.False(report.IsPrepared); Assert.False(report.Aborted);
    }

    /// <summary>实际数据解析失败也进入结束清理；不是仅覆盖开始事件自己抛错。</summary>
    [Fact]
    public async Task DataFailureFinishesWithoutPublishing()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json"); int finished = 0;
        report.RegisterJsonData("Items", "not-json");
        report.FinishReport += (_, _) => { finished++; Assert.False(report.IsPrepared); };
        await Assert.ThrowsAnyAsync<Exception>(() => report.PrepareAsync());
        Assert.Equal(1, finished); Assert.False(report.Aborted);
    }

    /// <summary>多个结束错误全部可诊断，并继续执行最后的清理订阅者。</summary>
    [Fact]
    public async Task MultipleFinishErrorsAreRetained()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json"); int tail = 0;
        report.RegisterJsonData("Items", "[]");
        Exception first = new InvalidOperationException("清理一"), second = new ArgumentException("清理二");
        report.FinishReport += (_, _) => throw first;
        report.FinishReport += (_, _) => throw second;
        report.FinishReport += (_, _) => tail++;
        AggregateException result = await Assert.ThrowsAsync<AggregateException>(() => report.PrepareAsync());
        Assert.Equal(new[] { first, second }, result.InnerExceptions);
        Assert.Equal(1, tail); Assert.False(report.IsPrepared);
    }

    /// <summary>预取消不进入事件；开始或结束中止只触发一对并使结果不可用。</summary>
    [Theory]
    [InlineData("pre", 0)]
    [InlineData("start", 1)]
    [InlineData("finish", 1)]
    public async Task CancellationHasDeterministicEventCounts(string phase, int expected)
    {
        using Report report = await Report.FromStringAsync(Template, "event.json");
        report.RegisterJsonData("Items", "[]"); int starts = 0, finishes = 0;
        report.StartReport += (_, _) => { starts++; if (phase == "start") report.Abort(); };
        report.FinishReport += (_, _) => { finishes++; if (phase == "finish") report.Abort(); };
        using CancellationTokenSource source = new(); if (phase == "pre") source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(source.Token));
        Assert.Equal(expected, starts); Assert.Equal(expected, finishes); Assert.True(report.Aborted); Assert.False(report.IsPrepared);
    }

    /// <summary>事件中重入准备明确拒绝，不递归触发生命周期；Clear保留订阅。</summary>
    [Fact]
    public async Task ReentrantPrepareRejectedAndClearKeepsSubscriptions()
    {
        using Report report = await Report.FromStringAsync(Template, "event.json"); int starts = 0, finishes = 0;
        report.StartReport += (_, _) =>
        {
            starts++;
            Task nested = report.PrepareAsync(); Assert.True(nested.IsFaulted);
            Assert.IsType<InvalidOperationException>(nested.Exception!.InnerException);
            Assert.Throws<InvalidOperationException>(() => report.Clear());
            report.RegisterJsonData("Items", "[]");
        };
        report.FinishReport += (_, _) => finishes++;
        await report.PrepareAsync(); report.Clear(); await report.LoadContentAsync(Template, "event.json"); await report.PrepareAsync();
        Assert.Equal(2, starts); Assert.Equal(2, finishes);
    }
}
