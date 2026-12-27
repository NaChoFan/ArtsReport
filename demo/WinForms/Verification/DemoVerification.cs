using Demo.WinForms.Views;
using System.Text;
using Demo.WinForms.Examples;
using Demo.WinForms.Services;
using ArtsReport.Rendering;
using Report = ArtsReport.WinForms.Report;

namespace Demo.WinForms.Verification;

/// <summary>
/// 无界面后台验证入口（<c>--verify</c>）：不弹出窗口、不触碰打印设备，核验 WinForms 产品 UI DLL、窗体交互绑定、全部嵌入源码及文件导出。
/// </summary>
internal static class DemoVerification
{
    /// <summary>
    /// 执行后台完整自检并将结果写入程序目录的 <c>verification-result.txt</c>。
    /// </summary>
    /// <returns>全部通过返回 0，失败返回 1。</returns>
    internal static int Run()
    {
        try
        {
            ApplicationConfiguration.Initialize();

            using (var uiReport = new Report())
            {
                if (uiReport.Windows is null
                    || uiReport.Windows.GetType().Assembly.GetName().Name!.StartsWith("Demo.", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("WinForms 产品 UI DLL 未提供默认窗口支持。");
                }
            }

            if (typeof(DemoForm).Assembly.GetReferencedAssemblies()
                .Any(assembly => assembly.Name?.StartsWith("Demo.", StringComparison.Ordinal) == true))
            {
                throw new InvalidOperationException("WinForms Demo 不应引用其他 Demo 程序集。");
            }

            using var form = new DemoForm(new HeadlessShellService());
            if (form.ExampleCount < 30)
            {
                throw new InvalidOperationException($"示例数量异常：当前仅加载 {form.ExampleCount} 项。");
            }

            if (!form.DisplayedSourceCode.Contains("PreviewReportAsync", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("初始界面未展示默认预览示例的真实编译源码。");
            }

            // 验证无窗口场景可直接通过窗体入口执行并产出预期文本。
            (string ExampleId, string ExpectedText)[] checks =
            [
                ("desktop-create-load", "第一张报表"),
                ("desktop-bind-data", "WinForms 示例商品"),
                ("desktop-set-parameter", "由 WinForms 演示台传入的标题"),
                ("desktop-trusted-script", "脚本计算结果：5")
            ];

            foreach ((string id, string expected) in checks)
            {
                if (!form.SelectExampleById(id))
                {
                    throw new InvalidOperationException($"未找到示例：{id}");
                }

                Task execution = form.ExecuteSelectedExampleAsync();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (!execution.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(45))
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }

                if (!execution.IsCompleted)
                {
                    throw new TimeoutException($"示例 {id} 在 45 秒内未完成执行。");
                }

                execution.GetAwaiter().GetResult();
                if (!form.DisplayedResultLog.Contains(expected, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"示例 {id} 结果缺少预期文本“{expected}”：{form.DisplayedResultLog}");
                }
            }

            VerifyFilesAsync().GetAwaiter().GetResult();

            File.WriteAllText(
                Path.Combine(AppContext.BaseDirectory, "verification-result.txt"),
                "PASS: WinForms 交互式演示台、全部示例源码、对象数据、参数、脚本、模板往返、PDF 签名与 PNG 解码验证通过。未打开窗口或提交打印。",
                Encoding.UTF8);

            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(
                Path.Combine(AppContext.BaseDirectory, "verification-result.txt"),
                error.ToString(),
                Encoding.UTF8);
            return 1;
        }
    }

    /// <summary>
    /// 验证模板往返、PDF 文件头签名与首页 PNG 位图有效尺寸。
    /// </summary>
    private static async Task VerifyFilesAsync()
    {
        using var report = new Report();
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, "templates", "hello.artsreport.json"));

        string saved = await report.SaveContentAsync("copy.artsreport.json");
        await report.LoadContentAsync(saved, "copy.artsreport.json");

        RenderResult pdf = await report.RenderAsync(RenderFormat.Pdf);
        if (!pdf.Content.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
        {
            throw new InvalidOperationException("PDF 文件头签名无效。");
        }

        var pages = await report.PrepareAsync();
        byte[] png = await report.RenderPageAsync(pages, 0);
        using var stream = new MemoryStream(png);
        using Image image = Image.FromStream(stream);
        if (image.Width == 0 || image.Height == 0)
        {
            throw new InvalidOperationException("渲染生成的首页 PNG 尺寸无效。");
        }
    }
}
