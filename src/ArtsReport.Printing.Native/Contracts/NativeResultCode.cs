namespace ArtsReport.Printing.Native;

/// <summary>
/// 定义 Native C ABI 使用的稳定返回码。
/// </summary>
public static class NativeResultCode
{
    /// <summary>
    /// 操作成功。
    /// </summary>
    public const int Success = 0;

    /// <summary>
    /// 入参无效。
    /// </summary>
    public const int InvalidArgument = 1;

    /// <summary>
    /// 模板、数据或输出文件处理失败。
    /// </summary>
    public const int OperationFailed = 2;

    /// <summary>
    /// 输出缓冲区空间不足。
    /// </summary>
    public const int BufferTooSmall = 3;
}
