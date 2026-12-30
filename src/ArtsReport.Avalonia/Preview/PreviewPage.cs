using Avalonia.Media.Imaging;
using ArtsReport.Desktop.Runtime.Preview;

namespace ArtsReport.Avalonia.Preview;

/// <summary>用于 Avalonia 页码选择和图像绑定的物理页。</summary>
/// <param name="index">从零开始的物理页下标。</param>
internal sealed class PreviewPage(int index) : PreviewPageItem<Bitmap>(index) { }
