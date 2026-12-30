namespace ArtsReport.Printing.Platform;

/// <summary>按提交时的设备状态和驱动交互需求区分 Windows 打印队列。</summary>
internal enum WindowsQueueKind
{
    /// <summary>设备、驱动或端口不可用，或者无法可靠读取状态。任何宿主都应停止提交。</summary>
    Unavailable,

    /// <summary>未发现需要用户选择输出位置的标志，可尝试直接提交。</summary>
    Direct,

    /// <summary>驱动可能要求选择输出文件或目标应用，只允许有交互桌面的宿主使用。</summary>
    Interactive
}
