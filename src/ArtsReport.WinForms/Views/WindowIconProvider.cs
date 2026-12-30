using System.Drawing;

namespace ArtsReport.WinForms.Views;

/// <summary>
/// 提供 ArtsReport WinForms 窗体共享的默认图标，从内嵌多分辨率 ICO 资源惰性加载并缓存，避免重复创建 GDI 句柄。
/// </summary>
internal static class WindowIconProvider
{
    private static readonly Lazy<Icon?> CachedIcon = new(LoadIcon);

    /// <summary>
    /// 获取共享的默认窗体图标；资源缺失时返回空。
    /// </summary>
    internal static Icon? DefaultIcon => CachedIcon.Value;

    private static Icon? LoadIcon()
    {
        using Stream? stream = typeof(WindowIconProvider).Assembly.GetManifestResourceStream("ArtsReport.Icon.ico");
        if (stream is null) return null;
        return new Icon(stream);
    }
}
