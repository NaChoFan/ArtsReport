using ArtsReport.Printing.Core;

namespace ArtsReport.Tests.Printing;

/// <summary>模拟当前账户的队列清单，不调用系统打印服务。</summary>
/// <param name="printers">按原始顺序返回的设备，可包含无默认设备的情况。</param>
internal sealed class QueueDiscoveryStub(params PrinterInfo[] printers) : IPrinterDiscovery
{
    /// <summary>记录查询次数，用于验证预取消和选项校验的先后顺序。</summary>
    internal int Calls { get; private set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult<IReadOnlyList<PrinterInfo>>(printers);
    }
}
