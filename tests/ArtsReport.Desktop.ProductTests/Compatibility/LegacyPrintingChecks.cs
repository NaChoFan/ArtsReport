using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastReport;
using ArtsReport.Printing.Core;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>以本地回执替代 Windows 队列，验证同步打印调用和真实打印页绘制，不访问打印机。</summary>
internal static class LegacyPrintingChecks
{
    /// <summary>在 STA 上使用独立的两页模板，覆盖直接打印、对话框取消和异常传播。</summary>
    internal static void Run()
    {
        const string template = """
            <Report>
              <ReportPage Name="First" PaperWidth="25.4" PaperHeight="50.8" LeftMargin="0" RightMargin="0" TopMargin="0" BottomMargin="0">
                <ReportTitleBand Name="Title" Height="32">
                  <TextObject Name="PrintOnly" Width="32" Height="32" Fill="#FF0000" Exportable="false"/>
                  <TextObject Name="NoPrint" Left="48" Width="32" Height="32" Fill="#0000FF" Printable="false"/>
                </ReportTitleBand>
              </ReportPage>
              <ReportPage Name="Second" PaperWidth="50.8" PaperHeight="50.8">
                <ReportTitleBand Name="Other" Height="16"/>
              </ReportPage>
            </Report>
            """;
        string file = Path.Combine(AppContext.BaseDirectory, $"print-{Guid.NewGuid():N}.frx");
        try
        {
            File.WriteAllText(file, template);
            using var report = new Report();
            var settings = report.PrintSettings;
            int calls = 0;
            settings.Submit = (options, prompt, pages, _) =>
            {
                calls++;
                if (prompt || options.PrinterName != "离线测试队列" || options.Copies != 3)
                    throw new InvalidOperationException("打印没有传递指定队列、份数或静默设置。");
                CheckPages(pages);
                return new PrintResult(true, "测试接收器已读取页面。");
            };
            report.Load(file);
            settings.Printer = "离线测试队列";
            settings.Copies = 3;
            settings.ShowDialog = false;
            // 旧调用方直接 Print，必须先隐式准备，再单次提交全部页面与份数。
            if (!report.Print() || calls != 1) throw new InvalidOperationException("直接打印未按一次作业提交。");

            settings.Copies = 0;
            ExpectFailure(report, "份数");
            if (calls != 1) throw new InvalidOperationException("非法份数仍提交到了队列。");
            settings.Copies = 1;
            settings.Printer = null;
            settings.Submit = (_, _, _, _) => new PrintResult(false, "模拟驱动拒绝");
            ExpectFailure(report, "模拟驱动拒绝");
            settings.Submit = (_, _, _, _) => throw new PrintException("模拟队列异常");
            ExpectFailure(report, "模拟队列异常");
            settings.Submit = (_, _, _, _) => null;
            ExpectFailure(report, "回执");
            settings.ShowDialog = true;
            settings.Submit = (options, prompt, _, _) => prompt && options.PrinterName is null
                ? null : throw new InvalidOperationException("对话框没有收到默认队列设置。");
            if (report.Print()) throw new InvalidOperationException("取消打印不能报告提交成功。");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>读取模拟提交中的图像，核对宽高、真实采样分辨率和打印专用筛选。</summary>
    /// <param name="pages">当前作业的固定分页器。</param>
    private static void CheckPages(DocumentPaginator pages)
    {
        if (!pages.IsPageCountValid || pages.PageCount != 2 || pages.GetPage(2) != DocumentPage.Missing)
            throw new InvalidOperationException("打印分页与模板不符。");
        using var first = pages.GetPage(0);
        using var second = pages.GetPage(1);
        if (first.Size != new Size(96, 192) || second.Size != new Size(192, 192))
            throw new InvalidOperationException("打印页面尺寸未按毫米转换为 WPF 坐标。");
        var drawing = ((DrawingVisual)first.Visual).Drawing.Children.OfType<ImageDrawing>().Single();
        var bitmap = new FormatConvertedBitmap((BitmapSource)drawing.ImageSource, PixelFormats.Bgra32, null, 0);
        if (bitmap.PixelWidth != 300 || bitmap.PixelHeight != 600)
            throw new InvalidOperationException("打印页未按 300 DPI 绘制。");
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(20, 20, 1, 1), pixel, 4, 0);
        if (pixel[2] != 255 || pixel[1] != 0 || pixel[0] != 0)
            throw new InvalidOperationException("仅禁用文件导出的内容应当打印。");
        bitmap.CopyPixels(new Int32Rect(180, 20, 1, 1), pixel, 4, 0);
        if (pixel.Any(channel => channel != 255))
            throw new InvalidOperationException("禁止打印的内容仍出现在打印页面。");
    }

    /// <summary>即使调用方忽略布尔结果，非取消类失败也必须抛出原始诊断。</summary>
    /// <param name="report">已注入离线接收器的报表。</param>
    /// <param name="expected">期望在异常中保留的诊断文本。</param>
    private static void ExpectFailure(Report report, string expected)
    {
        try { report.Print(); }
        catch (PrintException error) when (error.Message.Contains(expected, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"打印未正确抛出预期错误“{expected}”。");
    }
}
