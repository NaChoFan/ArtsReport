using ArtsReport.Tests.Fixtures;
using System.Collections;
using System.Reflection;
using ArtsReport.Data;
using ArtsReport.Integration;

namespace ArtsReport.Tests.Integration;

/// <summary>活动准备退出后释放绑定，不并发修改读取中的容器，也不接管宿主序列所有权。</summary>
public sealed class ReportDisposeBindingTests
{
    /// <summary>图和普通投影阻塞期间只取消；退出后对象、JSON及图身份均清空，枚举器正常释放。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveDisposalDefersBindingReleaseUntilReaderExits(bool graph)
    {
        using Report report = await Report.FromStringAsync("""
            {"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Items"}]}]}
            """);
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        HostRows rows = new(entered, release);
        if (graph) report.RegisterObjectGraph(rows, "Items");
        else report.RegisterData("Items", rows, row => new Dictionary<string, object?> { ["Name"] = row.Name });
        report.RegisterJsonData("Unused", "[]");
        ReportDataResolveOptions bindings = ReadPrivate<ReportDataResolveOptions>(report, "_data");
        Task operation = Task.Factory.StartNew(() => report.PrepareAsync(), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        await ConcurrentTestControl.RunAsync(entered, release, () =>
        {
            report.Dispose(); report.Dispose();
            Assert.False(operation.IsCompleted);
            Assert.NotEmpty(bindings.ObjectSources);
            Assert.Single(bindings.InlineJsonSources);
            if (graph) Assert.NotEmpty(ReadPrivate<IDictionary>(report, "_graphs"));
            Assert.Equal(0, rows.HostDisposals);
            return Task.CompletedTask;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(bindings.ObjectSources);
        Assert.Empty(bindings.InlineJsonSources);
        Assert.Empty(ReadPrivate<IDictionary>(report, "_graphs"));
        Assert.Empty(ReadPrivate<IDictionary>(report, "_retiredGraphSources"));
        Assert.Equal(1, rows.EnumeratorDisposals);
        Assert.Equal(0, rows.HostDisposals);
        Assert.Null(ReadPrivate<object?>(report, "_preparationCancellation"));
        Assert.Null(ReadPrivate<object?>(report, "_prepared"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.PrepareAsync());
    }

    /// <summary>结束回调内关闭实例，也必须释放图及未启用的普通绑定，不保留冻结结果。</summary>
    [Fact]
    public async Task DisposalFromFinishEventReleasesBindings()
    {
        using Report report = await Report.FromStringAsync("{}");
        report.RegisterObjectGraph(Array.Empty<Row>(), "Items");
        report.RegisterJsonData("Unused", "[]");
        report.FinishReport += (_, _) => report.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync());
        var bindings = ReadPrivate<ReportDataResolveOptions>(report, "_data");
        Assert.Empty(bindings.ObjectSources); Assert.Empty(bindings.InlineJsonSources);
        Assert.Empty(ReadPrivate<IDictionary>(report, "_graphs"));
        Assert.Null(ReadPrivate<object?>(report, "_prepared"));
    }

    // 直接核对所有权容器，避免依赖GC调度或弱引用寿命导致非确定性验收。
    private static T ReadPrivate<T>(Report report, string name) =>
        (T)typeof(Report).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(report)!;

    /// <summary>具体业务行供元数据发现使用。</summary>
    private sealed class Row
    {
        /// <summary>业务字段。</summary>
        public string Name => "不得发布";
    }

    /// <summary>整体由宿主拥有；枚举器与整体释放分别计数。</summary>
    private sealed class HostRows(ManualResetEventSlim entered, ManualResetEventSlim release) : IEnumerable<Row>, IDisposable
    {
        internal int HostDisposals, EnumeratorDisposals;
        /// <summary>模拟不可强杀的同步业务读取。</summary>
        public IEnumerator<Row> GetEnumerator()
        {
            try
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("测试读取未获释放信号。");
                yield return new Row();
            }
            finally { EnumeratorDisposals++; }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        /// <summary>不得由Report调用。</summary>
        public void Dispose() => HostDisposals++;
    }
}
