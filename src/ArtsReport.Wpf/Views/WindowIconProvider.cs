using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArtsReport.Wpf.Views;

/// <summary>
/// 提供 ArtsReport 桌面窗体共享的默认图标，从内嵌多分辨率 ICO 资源惰性加载并冻结。
/// </summary>
internal static class WindowIconProvider
{
    private static readonly Lazy<ImageSource?> CachedIcon = new(LoadIcon);

    /// <summary>
    /// 获取已冻结的默认窗体图标；资源缺失时返回空。
    /// </summary>
    internal static ImageSource? DefaultIcon => CachedIcon.Value;

    private static ImageSource? LoadIcon()
    {
        using Stream? stream = typeof(WindowIconProvider).Assembly.GetManifestResourceStream("ArtsReport.Icon.ico");
        if (stream is null) return null;

        BitmapFrame frame = BitmapFrame.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}
