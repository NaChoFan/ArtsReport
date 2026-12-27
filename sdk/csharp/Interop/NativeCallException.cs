namespace ArtsReport.NativeSdk;

/// <summary>
/// 表示 Native C ABI 调用失败时抛出的异常。
/// </summary>
public sealed class NativeCallException : InvalidOperationException
{
    /// <summary>
    /// 使用错误码和错误消息创建异常。
    /// </summary>
    /// <param name="resultCode">Native 返回码。</param>
    /// <param name="message">最近一次 Native 错误消息。</param>
    public NativeCallException(int resultCode, string message)
        : base(message)
    {
        ResultCode = resultCode;
    }

    /// <summary>
    /// 获取 Native 返回码。
    /// </summary>
    public int ResultCode { get; }
}
