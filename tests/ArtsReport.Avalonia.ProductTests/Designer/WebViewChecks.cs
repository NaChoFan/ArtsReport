using System.Data;
using Avalonia.Controls;
using Avalonia.Platform;
using ArtsReport.Avalonia.Views;

namespace ArtsReport.Avalonia.ProductTests.Designer;

/// <summary>用系统 WebView 执行 WASM 设计器，覆盖本机桥接、首次保存及控件释放。</summary>
internal static class WebViewChecks
{
    /// <summary>在一次设计会话中注册合成数据，保存后严格重读模板并核对业务表映射。</summary>
    /// <param name="owner">承载真实设计窗口的主窗口。</param>
    /// <param name="timeout">调度循环的最后期限，测试结束时通知循环退出。</param>
    /// <returns>全部检查和临时文件清理完成后结束，失败时传播原始异常。</returns>
    internal static async Task RunAsync(Window owner, CancellationTokenSource timeout)
    {
        string path = Path.Combine(Path.GetTempPath(), $"artsreport-{Guid.NewGuid():N}.frx");
        try
        {
            await Task.Yield();
            using var report = new Report();
            await report.LoadOrCreateAsync(path, timeout.Token);
            using var data = new DataSet();
            var lines = data.Tables.Add("Items");
            lines.Columns.Add("Title", typeof(string));
            lines.Rows.Add("webview-test-only </script> \"测试\"");
            report.RegisterData(data, "ds", true);

            using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(160));
            Task session = report.DesignAsync(lifetime.Token);
            try
            {
                if (session.IsCompleted) await session;
                var designer = owner.OwnedWindows.OfType<DesignerWindow>().Single();
                if (OperatingSystem.IsWindows()) designer.Position = owner.Position;
                await SaveAsync(designer, path, session, lifetime.Token);
                designer.Close();
            }
            catch
            {
                // 中断时等待窗口释放报表，主动取消产生的异常不能掩盖原始检查错误。
                lifetime.Cancel();
                try { await session; }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                throw;
            }
            await session;

            using var reopened = new Report();
            await reopened.LoadAsync(path, timeout.Token);
            if (owner.OwnedWindows.Count != 0 || reopened.Document.DataSources.Single().ReferenceName != "ds.Items"
                || (await File.ReadAllTextAsync(path, timeout.Token)).Contains("webview-test-only"))
                throw new InvalidDataException("设计器未关闭、业务表映射丢失或样本行写入了 FRX。");
        }
        finally
        {
            timeout.Cancel();
            File.Delete(path);
        }
    }

    /// <summary>等待真实网页完成握手，调用与保存按钮相同的脚本并等待宿主回执。</summary>
    /// <param name="designer">通过公开设计入口启动的窗口。</param>
    /// <param name="path">首次保存的临时目标，编辑前应不存在。</param>
    /// <param name="session">用于及时发现设计窗口提前退出的任务。</param>
    /// <param name="token">限定启动和保存的总时间。</param>
    /// <returns>磁盘写入和保存回执均已结束的任务。</returns>
    private static async Task SaveAsync(DesignerWindow designer, string path, Task session, CancellationToken token)
    {
        await designer.Completion.WaitAsync(token);
        if (designer.Failure is not null) throw new InvalidOperationException("设计器初始化失败。", designer.Failure);
        if (File.Exists(path)) throw new InvalidOperationException("未保存的草稿已写入磁盘。");
        // Linux 也可能装有 WPE，必须核实实际的 GTK 句柄，避免错误验收了另一种后端。
        if (OperatingSystem.IsLinux() && designer.Browser.TryGetPlatformHandle() is not IGtkWebViewPlatformHandle)
            throw new InvalidOperationException("此 Linux 验收要求实际使用 WebKitGTK。");
        await designer.Browser.InvokeScript("void window.artsReportHost.requestSave();");
        while (!File.Exists(path))
        {
            if (session.IsCompleted || designer.Status.Text?.StartsWith("保存失败") == true)
                throw new InvalidOperationException($"设计器没有保存模板。{designer.Status.Text}");
            await Task.Delay(100, token);
        }
        await designer.Completion.WaitAsync(token);
    }
}
