using System.Data;
using System.Text.Json;
using Avalonia.Controls;
using ArtsReport.Avalonia.Views;
using ArtsReport.Desktop.Shared.Designer;

namespace ArtsReport.Avalonia.ProductTests.Designer;

/// <summary>验证设计窗口的生成字段、离屏启动和提前取消，测试代码不依赖反射。</summary>
internal static class DesignerChecks
{
    /// <summary>创建带业务数据的内存草稿，在初始化期间取消并检查不会写入空文件。</summary>
    /// <param name="owner">离屏应用的主窗口。</param>
    /// <param name="timeout">控制调度循环的超时源，完成检查后停止循环。</param>
    internal static async Task RunAsync(Window owner, CancellationTokenSource timeout)
    {
        try
        {
            CheckMessageEncoding();
            string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.artsreport.json");
            using var report = new Report();
            await report.LoadOrCreateAsync(path);
            using var data = new DataSet();
            var lines = data.Tables.Add("Items");
            lines.Columns.Add("Name", typeof(string));
            lines.Rows.Add("离屏样例");
            report.RegisterData(data, "ds", true);
            if (report.Document.Pages.Count != 1 || report.Document.DataSources.Single().ReferenceName != "ds.Items")
                throw new InvalidOperationException("新建模板缺少默认页面或业务字段。");

            await CheckWindowAsync(owner, report, timeout.Token);
            if (owner.OwnedWindows.Count != 0 || File.Exists(path))
                throw new InvalidOperationException("取消后仍残留设计窗口或空白模板。");
        }
        finally
        {
            timeout.Cancel();
        }
    }

    /// <summary>验证宿主传入的空值和有特殊字符的内容能够以 JSON 参数原样往返。</summary>
    private static void CheckMessageEncoding()
    {
        const string value = "单据\"\\\n</script>";
        using var encoded = JsonDocument.Parse(DesignerBridgeProtocol.EncodeString(value));
        if (encoded.RootElement.GetString() != value || DesignerBridgeProtocol.EncodeString(null) != "null"
            || DesignerBridgeProtocol.EncodeString("") != "\"\"")
            throw new InvalidOperationException("设计器消息未保留原始内容。");
    }

    /// <summary>直接核对 AXAML 生成字段，使用真实本机站点启动窗口，等待导航开始后关窗。</summary>
    /// <param name="owner">离屏主窗口。</param>
    /// <param name="report">已登记业务表的设计草稿。</param>
    /// <param name="token">站点启动和本机请求的超时标记。</param>
    private static async Task CheckWindowAsync(Window owner, Report report, CancellationToken token)
    {
        var designer = new DesignerWindow(report, () => throw new InvalidOperationException("取消时不应保存。"), token);
        if (designer.Browser is null || designer.Status is null
            || designer.Browser != designer.FindControl<NativeWebView>("Browser")
            || designer.Status != designer.FindControl<TextBlock>("Status"))
            throw new InvalidOperationException("设计窗口没有绑定 AXAML 中的 WebView 或状态栏。");

        // 离屏平台没有 WebView2 需要的原生窗口句柄，保留已绑定的 WebView，但不挂入可视树。
        designer.Content = null;
        Task session = designer.ShowDialog(owner);
        try
        {
            while (designer.Browser.Source is null && !session.IsCompleted)
                await Task.Delay(10, token);
            if (designer.Browser.Source is not { IsLoopback: true, AbsolutePath: "/index.html" } address)
                throw new InvalidOperationException("设计器未发起本地导航。", designer.Failure);
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
            string html = await http.GetStringAsync(address, token);
            if (!html.Contains("blazor.webassembly.js", StringComparison.Ordinal))
                throw new InvalidOperationException("设计器首页缺少 WASM 启动脚本。");
        }
        finally
        {
            designer.RequestCancellation();
            await session;
            await designer.DisposeSessionAsync();
        }
        if (designer.Failure is not null)
            throw new InvalidOperationException("设计器关闭失败。", designer.Failure);
    }
}
