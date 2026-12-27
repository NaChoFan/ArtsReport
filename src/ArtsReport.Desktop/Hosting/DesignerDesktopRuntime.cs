namespace ArtsReport.Desktop.Hosting;

/// <summary>
/// 保存桌面应用运行期间共享的设计器宿主状态。
/// </summary>
public static class DesignerDesktopRuntime
{
    /// <summary>
    /// 获取或设置本地设计器宿主。
    /// </summary>
    public static LocalDesignerHost? Host { get; set; }

    /// <summary>
    /// 获取本地设计器启动失败时的中文错误信息。
    /// </summary>
    public static string? StartupError { get; private set; }

    /// <summary>
    /// 记录本地设计器启动失败信息，并清空宿主实例。
    /// </summary>
    /// <param name="exception">启动异常。</param>
    public static void SetStartupError(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Host = null;
        StartupError = $"本地设计器服务启动失败：{exception.Message}";
    }

    /// <summary>
    /// 异步停止并释放当前本地设计器宿主，同时清空共享引用。
    /// </summary>
    /// <remarks>此方法应在 Avalonia UI 消息循环结束后调用，避免 UI 线程同步等待宿主停止。</remarks>
    /// <returns>表示停止操作的任务。</returns>
    public static async Task StopHostAsync()
    {
        LocalDesignerHost? host = Host;
        Host = null;
        if (host is not null)
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 清空桌面运行时状态，主要用于测试和重新初始化。
    /// </summary>
    public static void Reset()
    {
        Host = null;
        StartupError = null;
    }
}
