using System.IO;
using FastReport;
using FastReport.Utils;
using ArtsReport.Layout;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>用同一份双页 FRX 检查旧入口语言资源、单双遍页数及独立 SDK 的默认语义。</summary>
internal static class LegacyPageNumberChecks
{
    /// <summary>在当前 STA 调度器上通过旧窗口协议读取准备结果，不打开窗口、不访问打印设备。</summary>
    /// <param name="root">当前测试独占的临时模板与语言包目录。</param>
    internal static void Run(string root)
    {
        string path = Path.Combine(root, "page-numbers.frx");
        string locale = Path.Combine(root, "page-numbers.frl");
        var windows = new LegacyReportWindows();
        using var report = new Report(windows);
        File.WriteAllText(path, Template(false));
        report.Load(path);
        report.Show(true);
        Check(windows.Texts, "第1页|第1页共0页|1/0|1/0", "第2页|第2页共0页|2/0|2/0");

        // 语言包允许交换页码占位符的顺序，不能用中文字符串拼接代替。
        File.WriteAllText(locale, """
            <Locale><Misc><PageN Text="Seite {0}"/><PageNofM Text="{1} Seiten, Nr. {0}"/></Misc></Locale>
            """);
        Res.LoadLocale(locale);
        report.Prepare();
        report.Show(true);
        Check(windows.Texts, "Seite 1|0 Seiten, Nr. 1|1/0|1/0", "Seite 2|0 Seiten, Nr. 2|2/0|2/0");

        // 在加载 FRL 的同一进程中，原生 SDK 仍应自动计算物理总页数并使用英文页码。
        Task.Run(async () =>
        {
            using var sdk = new ArtsReport.Integration.Report();
            await sdk.LoadAsync(path);
            var layout = await sdk.PrepareAsync();
            Check(layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components)
                .Select(c => c.Content).OfType<TextLayoutContent>().Select(t => t.Text),
                "Page 1|Page 1 of 2|1/2|1/2", "Page 2|Page 2 of 2|2/2|2/2");
        }).GetAwaiter().GetResult();

        File.WriteAllText(path, Template(true));
        report.Load(path);
        report.Show(true);
        Check(windows.Texts, "Seite 1|2 Seiten, Nr. 1|1/2|1/2", "Seite 2|2 Seiten, Nr. 2|2/2|2/2");
    }

    /// <summary>只改变 DoublePass 标记，分别覆盖页眉、普通文本及系统变量的大小写。</summary>
    /// <param name="doublePass">是否显式要求首遍统计物理页数。</param>
    /// <returns>不包含脚本、数据连接和外部内容的独立 FRX。</returns>
    private static string Template(bool doublePass) => $$"""
        <Report {{(doublePass ? "DoublePass=\"true\"" : "")}}>
          <ReportPage Name="A">
            <PageHeaderBand Name="Header" Height="28">
              <TextObject Name="Heading" Width="600" Height="26" Text="[PageN]|[PageNofM]|[Page]/[TotalPages]|[Page#]/[TotalPages#]"/>
            </PageHeaderBand>
            <ReportTitleBand Name="Title" Height="24"/>
          </ReportPage>
          <ReportPage Name="B">
            <ReportTitleBand Name="Tail" Height="28">
              <TextObject Name="Last" Width="600" Height="26" Text="[pagen]|[pagenofm]|[page]/[totalpages]|[page#]/[totalpages#]"/>
            </ReportTitleBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>检查实际布局中的两个完整字符串，确保没有把复合页码当成普通字段替换。</summary>
    /// <param name="actual">按物理页和排版次序提取的文本。</param>
    /// <param name="first">首页应显示的组合。</param>
    /// <param name="last">第二页应显示的组合。</param>
    /// <exception cref="InvalidOperationException">页码、总页数或文字格式发生偏差。</exception>
    private static void Check(IEnumerable<string> actual, string first, string last)
    {
        string[] values = actual.ToArray();
        if (!values.SequenceEqual([first, last]))
            throw new InvalidOperationException("页码与预期不符，实际为 " + string.Join(" / ", values));
    }
}
