using System.Data;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ArtsReport.Desktop.ProductTests.Compatibility;
using ArtsReport.Desktop.Runtime.Preview;
using ArtsReport.Layout;
using ArtsReport.Wpf.Preview;
using ProductReport = ArtsReport.Wpf.Report;

namespace ArtsReport.Desktop.ProductTests.Preview;

/// <summary>用可观测释放状态的流代替位图，验证大报表首屏、逐页访问、过期结果及资源上界。</summary>
internal static class PreviewPageCacheChecks
{
    /// <summary>单独进程中排版真实的逐页明细。时间仅供本机比较，验收以页数、内容和缓存上界为准。</summary>
    /// <param name="count">目标物理页数，每页一条不同的明细。</param>
    /// <returns>测量和所有页面导出检查完成的任务。</returns>
    internal static async Task MeasureAsync(int count)
    {
        using ProductReport report = new();
        await report.LoadFromStringAsync("""
            {"name":"Preview","dataSources":[{"name":"Items","fields":[{"name":"Label"}]}],
            "pages":[{"name":"Paper","bands":[{"name":"Rows","kind":"Data","height":155,"dataSourceName":"Items",
            "components":[{"$type":"text","name":"Value","width":65,"height":9,"expression":"[Fields.Label]"}]}]}]}
            """);
        string[] labels = Enumerable.Range(1, count).Select(i => $"Item-{i:D4}").ToArray();
        report.RegisterJsonData("Items", JsonSerializer.Serialize(labels.Select(label => new { Label = label })));
        var timer = Stopwatch.StartNew();
        var layout = await report.PrepareAsync();
        double prepare = timer.Elapsed.TotalMilliseconds;
        Check(layout.Pages.Count == count, $"预期 {count} 页，实际得到 {layout.Pages.Count} 页。");
        using PreviewModel model = new(report, null, "打印", default);
        timer.Restart();
        await model.ReplaceAsync(layout, default);
        double first = timer.Elapsed.TotalMilliseconds;
        Check(model.Ready && model.Pages.Count(page => page.Image is not null) == 1, "首屏解码页数不符。");
        List<double> samples = [];
        foreach (int index in new[] { 1, 2, 3, count / 2, count - 1 })
        {
            timer.Restart();
            model.SelectedPage = model.Pages[index];
            await model.PendingOperation;
            samples.Add(timer.Elapsed.TotalMilliseconds);
            Check(model.CurrentPageIndex == index && model.SelectedPage?.Image is not null
                && model.Pages.Count(page => page.Image is not null) <= 3, "实际翻页或缓存容量异常。");
        }
        using var process = Process.GetCurrentProcess();
        double peak = process.PeakWorkingSet64 / 1048576d;
        await LegacyContinuationChecks.CheckExportAsync(model, labels);
        Console.WriteLine($"页数={count}，准备={prepare:F1} ms，首页解码={first:F1} ms，" +
            $"五次翻页中位数={samples.Order().ElementAt(2):F1} ms，导出前进程峰值工作集={peak:F1} MiB，整单内容核对通过。");
    }

    /// <summary>在与桌面预览相同的单线程上下文中运行，不依赖机器性能或真实打印设备。</summary>
    /// <param name="path">带有实际明细的测试模板。</param>
    /// <param name="data">在内存中构造的示例数据。</param>
    /// <returns>全部跳页和取消工作结束的任务。</returns>
    internal static async Task RunAsync(string path, DataSet data)
    {
        await CheckWindowAsync(path, data);
        foreach (int count in new[] { 100, 1000 })
        {
            ReportLayoutDocument layout = new() { Pages = Enumerable.Range(0, count).Select(_ => new ReportLayoutPage()).ToList() };
            List<MemoryStream> images = [];
            TaskCompletionSource started = new(), resume = new();
            int active = 0, peak = 0;
            bool pause = false, fail = false;
            async Task<MemoryStream> RenderAsync(ReportLayoutDocument source, int index, CancellationToken token)
            {
                Check(source == layout && index < count, "翻页请求脱离了当前布局。");
                peak = Math.Max(peak, ++active);
                try
                {
                    if (fail) throw new InvalidOperationException("模拟单页解码失败");
                    if (pause)
                    {
                        started.TrySetResult();
                        await resume.Task; // 模拟已经开始、无法中断的解码。
                    }
                    MemoryStream image = new();
                    images.Add(image);
                    return image;
                }
                finally { active--; }
            }
            PreviewPageCache<MemoryStream, PreviewPageItem<MemoryStream>> cache = new(i => new(i), RenderAsync);
            await cache.ReplaceAsync(layout, 0, () => true, default);
            Check(cache.Pages.Count == count && images.Count == 1 && cache.Selected?.Image is not null,
                "大报表未按首屏单页加载。");
            for (int index = 1; index < count; index++)
            {
                cache.Navigate(cache.Pages[index], default, () => { });
                await cache.Pending;
                Check(cache.Selected?.Index == index && cache.Selected.Image is not null, "翻页完成后未显示目标图像。");
                Check(images.Count(image => image.CanRead) <= 3, "缓存保留超过三页位图。");
            }
            cache.Navigate(cache.Pages[count - 2], default, () => { });
            Check(images.Count == count && cache.Selected?.Image is not null, "回看上一页未命中缓存。");
            pause = true;
            cache.Navigate(cache.Pages[0], default, () => { });
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cache.Navigate(cache.Pages[1], default, () => { });
            cache.Navigate(cache.Pages[2], default, () => { });
            resume.SetResult();
            await cache.Pending;
            Check(peak == 1 && images.Count == count + 2 && !images[count].CanRead && cache.Selected?.Index == 2,
                "跳页未合并请求或保留了过期位图。");
            fail = true;
            cache.Navigate(cache.Pages[3], default, () => { });
            await cache.Pending;
            Check(cache.Error is not null && cache.Selected?.Index == 2, "单页失败后未回到最后可见页。");
            fail = false;
            cache.Navigate(cache.Pages[3], default, () => { });
            await cache.Pending;
            Check(cache.Error is null && cache.Selected?.Index == 3, "单页失败后不能重试。");
            started = new();
            resume = new();
            cache.Navigate(cache.Pages[4], default, () => { });
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cache.Clear();
            resume.SetResult();
            await cache.Pending;
            Check(cache.Selected is null && cache.Pages.Count == 0 && images.All(image => !image.CanRead),
                "窗口关闭后仍保留页面或迟到位图。");
        }
    }

    /// <summary>模拟窗口打开、刷新抢先完成、首屏故障和关窗取消。所有回调在单个界面调度线程运行。</summary>
    /// <param name="report">已有准备结果的业务报表。</param>
    /// <param name="layout">已核对的整单。</param>
    /// <returns>关闭和首屏任务全部退出。</returns>
    private static async Task CheckInitialLoadAsync(ProductReport report, ReportLayoutDocument layout)
    {
        int calls = 0, ready = 0, closed = 0;
        using (PreviewSession session = new(default, (current, _) =>
        {
            Check(ReferenceEquals(current, layout), "已准备的窗口重复取数。");
            calls++;
            return Task.CompletedTask;
        }))
        {
            session.StartInitialLoad(report, null, () => closed++, () => ready++);
            session.StartInitialLoad(report, null, () => closed++, () => ready++);
            Check(calls == 0, "首屏工作阻塞窗口打开事件。");
            await session.DrainAsync();
            Check(calls == 1 && ready == 1 && closed == 0, "首屏未完成或重复通知宿主。");
        }

        ReportLayoutDocument fresh = new();
        using (PreviewSession session = new(default, (current, _) =>
        {
            Check(current == fresh, "较早的首屏覆盖了已经送达的刷新。");
            calls++;
            return Task.CompletedTask;
        }))
        {
            session.StartInitialLoad(report, layout, () => closed++, () => ready++);
            await session.ReplaceAsync(fresh, default);
            await session.DrainAsync();
            Check(calls == 2 && ready == 2 && closed == 0, "刷新后的首屏通知次数不符。");
        }

        var failure = new InvalidDataException("首屏解码失败");
        using (PreviewSession session = new(default, (_, _) => Task.FromException(failure)))
        {
            session.StartInitialLoad(report, layout, () => closed++, () => ready++);
            try { await session.DrainAsync(); throw new InvalidOperationException("首屏错误被吞掉。"); }
            catch (InvalidDataException error) when (ReferenceEquals(error, failure)) { }
            Check(closed == 1 && ready == 2, "首屏失败没有请求关闭或仍报告就绪。");
        }

        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using (PreviewSession session = new(default, (_, token) =>
        {
            started.SetResult();
            return Task.Delay(Timeout.Infinite, token);
        }))
        {
            session.StartInitialLoad(report, layout, () => closed++, () => ready++);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            session.Close();
            await session.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(session.IsClosed && ready == 2 && closed == 1, "主动关闭后仍收到迟到的首屏通知。");
        }
    }

    /// <summary>用独立的真实 WPF 模型验证首屏、连续跳转、刷新和关闭，无需发送打印任务。</summary>
    /// <param name="path">已有的测试模板路径。</param>
    /// <param name="data">四行合成数据。</param>
    /// <returns>模型关闭且所有任务完成。</returns>
    private static async Task CheckWindowAsync(string path, DataSet data)
    {
        using ProductReport report = new();
        await report.LoadAsync(path);
        report.RegisterData(data, "ds", true);
        var layout = await report.PrepareAsync();
        await CheckInitialLoadAsync(report, layout);
        // 独立准备页重复引用同一物理页，隔离大布局的数据准备成本，只检查预览行为。
        layout.Pages = Enumerable.Repeat(layout.Pages[0], 1000).ToList();
        using PreviewModel model = new(report, _ => throw new InvalidOperationException("翻页不应发起打印。"), "打印", default);
        await model.ReplaceAsync(layout, default);
        Check(model.Ready && model.SelectedPage?.Image is not null && model.Pages.Count(p => p.Image is not null) == 1,
            "WPF 首屏没有只准备一张位图。");
        model.NextPageCommand.Execute(null);
        model.LastPageCommand.Execute(null);
        Check(model.CurrentPageIndex == 999 && !model.PrintCommand.CanExecute(null), "跳转中不能继续选页或允许过早输出。");
        await model.PendingOperation;
        Check(model.SelectedPage?.Image is not null && model.CurrentPageIndex == 999 && model.PrintCommand.CanExecute(null)
            && model.CurrentLayout == layout && layout.Pages.Count == 1000, "跳到尾页后没有恢复整单输出。");
        var old = model.Pages;
        await model.ReplaceAsync(layout, default);
        Check(model.CurrentPageIndex == 999 && model.SelectedPage?.Image is not null && old.All(p => p.Image is null),
            "更新预览后未保持目标页码或仍然持有上一批次的图像。");
        model.SelectedPage = old[0];
        Check(model.CurrentPageIndex == 999, "旧批次选页污染了更新后的窗口。");
        model.FirstPageCommand.Execute(null);
        model.Close();
        await model.PendingOperation;
        Check(model.Pages.Count == 0 && !model.Ready && model.CurrentLayout is null, "关闭后旧图被重新发布。");
    }

    /// <summary>报告本次回归未满足的具体约束。</summary>
    /// <param name="valid">约束是否满足。</param>
    /// <param name="message">违反约束时的提示。</param>
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
