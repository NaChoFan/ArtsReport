namespace ArtsReport.Printing.Core;

/// <summary>
/// 定义平台无关打印服务。
/// </summary>
public interface IPrintService
{
    /// <summary>
    /// 获取可用打印机集合。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>打印机集合。</returns>
    Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 执行打印任务。
    /// </summary>
    /// <param name="job">报表打印使用内存中的 Layout。已有 PDF 等文件打印才使用 FilePath，调用方保留内容的所有权。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>打印结果。</returns>
    Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default);
}
