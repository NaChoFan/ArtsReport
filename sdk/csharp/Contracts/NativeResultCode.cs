namespace ArtsReport.NativeSdk;

/// <summary>
/// 定义 Native C ABI 使用的稳定返回码。
/// </summary>
public static class NativeResultCode
{
    /// <summary>
    /// 表示调用成功。
    /// </summary>
    public const int Success = 0;

    /// <summary>
    /// 表示调用参数无效。
    /// </summary>
    public const int InvalidArgument = 1;

    /// <summary>
    /// 表示调用执行失败。
    /// </summary>
    public const int OperationFailed = 2;

    /// <summary>
    /// 表示调用方提供的输出缓冲区过小。
    /// </summary>
    public const int BufferTooSmall = 3;

    /// <summary>调用的运行时未安装相应的可选功能。</summary>
    public const int FeatureUnavailable = 4;
}
