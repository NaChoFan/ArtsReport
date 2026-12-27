namespace FastReport.Utils;

/// <summary>旧 WPF 宿主共用的窗口偏好，不存储报表实例和业务数据。</summary>
public static class Config
{
    /// <summary>获取后续打开的预览窗口使用的显示设置。</summary>
    public static PreviewSettings PreviewSettings { get; } = new();
}
