using Avalonia.Controls;

namespace ArtsReport.Avalonia.Views;

/// <summary>
/// 提供 ArtsReport Avalonia 窗体共享的默认图标，从内嵌多分辨率 ICO 资源惰性加载。
/// </summary>
internal static class WindowIconProvider
{
    private static readonly Lazy<WindowIcon?> CachedIcon = new(LoadIcon);

    /// <summary>
    /// 获取默认窗体图标；资源缺失时返回空。
    /// </summary>
    internal static WindowIcon? DefaultIcon => CachedIcon.Value;

    private static WindowIcon? LoadIcon()
    {
        using Stream? stream = typeof(WindowIconProvider).Assembly.GetManifestResourceStream("ArtsReport.Icon.ico");
        return stream is null ? null : new WindowIcon(stream);
    }
}
