using System.Windows.Media;

namespace ArtsReport.Wpf.Preview;

/// <summary>单个预览页的显示名称与已解码图像，原始流在解码后即可释放。</summary>
/// <param name="Name">页码选择框中显示的物理页名称。</param>
/// <param name="Image">预览用途渲染的只读位图。</param>
internal sealed record PreviewPage(string Name, ImageSource Image);
