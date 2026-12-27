using System.IO;
using System.Text;
using Demo.Examples.Catalog;
using Demo.Wpf.Examples;
using Demo.Wpf.Services;
using Demo.Wpf.ViewModels;
using ArtsReport.Rendering;
using Report = ArtsReport.Wpf.Report;

namespace Demo.Wpf.Verification;

/// <summary>
/// 无界面后台验证入口（<c>--verify</c>）：检查 WPF 产品 UI DLL 依赖、MVVM 视图模型、源码嵌入资源及核心调用链路，不弹出窗口或操作打印设备。
/// </summary>
internal static class DemoVerification
{
    /// <summary>
    /// 执行后台完整验证并将结果写入程序目录的 <c>verification-result.txt</c>。
    /// </summary>
    /// <returns>全部通过返回 0，失败返回 1。</returns>
    internal static async Task<int> RunAsync()
    {
        try
        {
            if (typeof(DemoVerification).Assembly.GetReferencedAssemblies()
                .Any(assembly => assembly.Name is "Demo.Shared" or "Demo.Business"))
            {
                throw new InvalidOperationException("存在不应引用的旧共享项目程序集。");
            }

            using (var uiReport = new Report())
            {
                if (uiReport.Windows is null
                    || uiReport.Windows.GetType().Assembly.GetName().Name!.StartsWith("Demo.", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("WPF 产品 UI DLL 未提供默认窗口支持。");
                }
            }

            // 验证 ViewModel 与全部示例的元数据、源码资源及无窗口示例调用。
            var viewModel = new MainWindowViewModel(new HeadlessShellService(), () => CancellationToken.None);
            foreach (ExampleDescriptor example in viewModel.FilteredExamples)
            {
                string source = example.ReadSource();
                if (string.IsNullOrWhiteSpace(source))
                {
                    throw new InvalidOperationException($"示例“{example.Title}”缺少嵌入源码。");
                }
            }

            string dataCsv = await DesktopReportExamples.BindObjectDataAsync("本程序依赖验证商品", 2, 100m);
            if (!dataCsv.Contains("本程序依赖验证商品", StringComparison.Ordinal) || !dataCsv.Contains("200", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("对象数据绑定未生效。");
            }

            string scriptOutput = await DesktopReportExamples.ExecuteTrustedScriptAsync();
            if (!scriptOutput.Contains("脚本计算结果：5", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"可信脚本结果不符合预期：{scriptOutput}");
            }

            using var report = new Report();
            await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, "templates", "hello.artsreport.json"));
            RenderResult pdf = await report.RenderAsync(RenderFormat.Pdf);
            if (!pdf.Content.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
            {
                throw new InvalidOperationException("PDF 文件头签名无效。");
            }

            var pages = await report.PrepareAsync();
            byte[] png = await report.RenderPageAsync(pages, 0);
            if (!png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            {
                throw new InvalidOperationException("首页 PNG 文件头签名无效。");
            }

            using var copy = new Report();
            await copy.LoadContentAsync(await report.SaveContentAsync("copy.artsreport.json"), "copy.artsreport.json");

            File.WriteAllText(
                Path.Combine(AppContext.BaseDirectory, "verification-result.txt"),
                "PASS: WPF MVVM 演示台、全部示例源码资源、对象数据、脚本、PDF、PNG、模板往返与产品 UI 依赖验证通过。未打开窗口或提交打印。",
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
}
