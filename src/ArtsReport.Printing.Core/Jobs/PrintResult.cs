namespace ArtsReport.Printing.Core;

/// <summary>
/// 表示打印结果。
/// </summary>
public sealed class PrintResult
{
    /// <summary>
    /// 初始化 <see cref="PrintResult"/> 类的新实例。
    /// </summary>
    /// <param name="success">是否成功提交到已实现的打印后端；不证明设备已经实际出纸。</param>
    /// <param name="message">结果消息。</param>
    public PrintResult(bool success, string message)
    {
        Success = success;
        Message = message;
    }

    /// <summary>
    /// 获取是否成功提交到已实现的打印后端；安全校验模式或未实现后端返回false，true也不证明实际出纸完成。
    /// </summary>
    public bool Success { get; }

    /// <summary>
    /// 获取结果消息。
    /// </summary>
    public string Message { get; }
}
