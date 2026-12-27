using System.IO;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;

namespace Demo.Examples.Export;

/// <summary>
/// 示例：使用关闭系统打印的 <see cref="PlatformPrintService"/> 在离线环境中校验页码范围、份数与双面选项（不出纸）。
/// 适用场景：自动化测试、打印前参数预检或 CI 环境验证打印管线。
/// </summary>
public static class PrintRehearsal
{
    /// <summary>
    /// 准备报表后使用 <see cref="PrintPageRange.Validate"/> 校验页码范围，并在演练模式下执行 <c>PrintPreparedAsync</c>。
    /// </summary>
    /// <param name="pageRange">从 1 开始的页码范围表达式（例如 <c>1</c> 或 <c>1-1</c>）。</param>
    /// <param name="copies">打印份数（必须为正整数，默认 2 份）。</param>
    /// <param name="duplex">是否启用双面打印选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含校验结果与演练回执消息的纯文本 UTF-8 字节数组。</returns>
    public static async Task<byte[]> ValidatePrintSettingsAsync(
        string pageRange = "1",
        int copies = 2,
        bool duplex = true,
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

        // 第 2 步：先校验页码范围是否落在总页数内（越界时立即抛出明确异常）。
        var options = new PrintOptions
        {
            Copies = copies,
            PageRange = pageRange,
            Duplex = duplex
        };
        PrintPageRange.Validate(options.PageRange, layout.Pages.Count);

        // 第 3 步：调用演练打印；因已禁用系统提交，result.Success 为 false 并返回明确原因。
        PrintResult result = await report.PrintPreparedAsync(options, cancellationToken).ConfigureAwait(false);

        string summary =
            $"总页数：{layout.Pages.Count} 页\n" +
            $"演练参数：页码={options.PageRange}，份数={options.Copies}，双面={(options.Duplex ? "是" : "否")}\n" +
            $"演练回执：{result.Message}";

        return Encoding.UTF8.GetBytes(summary);
    }
}
