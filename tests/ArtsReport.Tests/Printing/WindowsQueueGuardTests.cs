using ArtsReport.Printing.Platform;

namespace ArtsReport.Tests.Printing;

/// <summary>用 Winspool 队列快照检查桌面与后台的目标分类，不访问系统设备或提交作业。</summary>
public sealed class WindowsQueueGuardTests
{
    /// <summary>虚拟驱动和文件端口各自足以要求交互。队列改名或使用自定义端口时仍按驱动处理。</summary>
    /// <param name="ports">单个端口或打印池的逗号分隔端口。</param>
    /// <param name="driver">驱动标识，与用户设置的显示名称无关。</param>
    [Theory]
    [InlineData("PORTPROMPT:", "Microsoft Print To PDF")]
    [InlineData("PORTPROMPT:", "Microsoft XPS Document Writer v4")]
    [InlineData("CUSTOM:", "Third Party Pdf Printer")]
    [InlineData("CUSTOM:", "Microsoft XPS Document Writer")]
    [InlineData("CUSTOM:", "Send to OneNote")]
    [InlineData("FILE:", "Generic")]
    [InlineData("XPSPORT:", "Generic")]
    [InlineData("USB001, portprompt: ", "Generic")]
    public void VirtualTargetsRequireAnInteractiveHost(string ports, string driver)
    {
        Assert.Equal(WindowsQueueKind.Interactive, WindowsQueueGuard.Classify(0, 0, ports, driver));
    }

    /// <summary>允许驱动交互也不能覆盖离线、暂停、缺纸、传真、无效端口或不完整的驱动信息。</summary>
    /// <param name="attributes">队列属性位。</param>
    /// <param name="status">设备当前状态位。</param>
    /// <param name="ports">包含不可用成员时拒绝整个打印池。</param>
    /// <param name="driver">队列驱动标识，缺失时不得放行。</param>
    [Theory]
    [InlineData(0x400, 0, "PORTPROMPT:", "PDF")]
    [InlineData(0x4000, 0, "USB001", "Generic")]
    [InlineData(0, 0x80, "PORTPROMPT:", "PDF")]
    [InlineData(0, 0x01, "USB001", "Generic")]
    [InlineData(0, 0x10, "USB001", "Generic")]
    [InlineData(0, 0, "PORTPROMPT:,NUL:", "PDF")]
    [InlineData(0, 0, "FAX:", "PDF")]
    [InlineData(0, 0, "SHRFAX:", "Generic")]
    [InlineData(0, 0, "FILE:", "Microsoft Fax")]
    [InlineData(0, 0, "USB001,", "Generic")]
    [InlineData(0, 0, null, "PDF")]
    [InlineData(0, 0, "FILE:", " ")]
    public void InvalidTargetsRemainBlocked(int attributes, int status, string? ports, string? driver)
    {
        Assert.Equal(WindowsQueueKind.Unavailable, WindowsQueueGuard.Classify(attributes, status, ports, driver));
    }

    /// <summary>普通队列可在桌面与后台直接提交，正在打印其他作业不代表设备离线。</summary>
    [Fact]
    public void HealthyPrinterRemainsAvailableWithoutInteraction()
    {
        Assert.Equal(WindowsQueueKind.Direct, WindowsQueueGuard.Classify(0, 0x400, "USB001,IP_001", "Laser"));
    }
}
