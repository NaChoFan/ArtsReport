using System.IO;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace Demo.Examples.Export;

/// <summary>
/// 示例：校验页码范围，使用关闭系统打印的 <see cref="PlatformPrintService"/> 演练整份报表的打印（不出纸）。
/// 适用场景：自动化测试、打印前参数预检或 CI 环境验证打印管线。
/// </summary>
public static class PrintRehearsal
{
    /// <summary>
    /// 准备报表后使用 <see cref="PrintPageRange.Validate"/> 校验页码范围，并在演练模式下执行 <c>PrintPreparedAsync</c>。
    /// </summary>
    /// <param name="pageRange">仅用于独立校验的页码范围表达式，例如 <c>1</c> 或 <c>1-1</c>。</param>
    /// <param name="copies">打印份数，允许 1 至 99 份，默认 2 份。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含校验结果与演练回执消息的纯文本 UTF-8 字节数组。</returns>
    public static async Task<byte[]> ValidatePrintSettingsAsync(
        string pageRange = "1",
        int copies = 2,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：显式关闭真实设备发现与系统提交，确保本次演练不会触碰任何物理打印机。
        var rehearsalPrintService = new PlatformPrintService(new PlatformPrintServiceOptions
        {
            EnableSystemPrinting = false,
            EnableSystemPrinterDiscovery = false
        });

        using Report report = new(printing: rehearsalPrintService);
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "hello.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.SetParameter("Caption", "离线打印参数演练");
        var layout = await report.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // 第 2 步：独立校验页码。布局队列只支持指定设备和份数，不接受页码或双面设置。
        PrintPageRange.Validate(pageRange, layout.Pages.Count);

        // 第 3 步：读取演练回执。系统提交已关闭，受理作业也不会出纸。
        var options = new PrintOptions { Copies = copies };
        PrintResult result = await report.PrintPreparedAsync(options, cancellationToken).ConfigureAwait(false);

        string summary =
            $"总页数：{layout.Pages.Count} 页\n" +
            $"页码范围校验通过：{pageRange}\n" +
            $"整份报表演练份数：{options.Copies}\n" +
            $"演练回执：{result.Message}";

        return Encoding.UTF8.GetBytes(summary);
    }
}
