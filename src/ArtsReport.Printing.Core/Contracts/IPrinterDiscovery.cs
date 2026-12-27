namespace ArtsReport.Printing.Core;

/// <summary>查询当前运行账户可见的真实打印机；不提交任务、不把枚举成功当作设备在线或已经出纸。</summary>
public interface IPrinterDiscovery
{
    /// <summary>异步查询打印机快照；无设备返回空集合，查询失败明确抛出PrintException。</summary>
    /// <param name="cancellationToken">取消令牌；底层系统调用期间不能保证立即中断。</param>
    /// <returns>名称、默认标记与已知状态。</returns>
    Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default);
}
