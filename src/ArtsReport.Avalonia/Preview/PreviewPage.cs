using Avalonia.Media.Imaging;

namespace ArtsReport.Avalonia.Preview;

/// <summary>与当前物理页对应的显示项。切换布局和关闭窗口时由预览模型统一释放位图。</summary>
/// <param name="Name">用于选页的物理页码，从 1 开始。</param>
/// <param name="Image">已完成解码且不依赖原始流的页面图像。</param>
internal sealed record PreviewPage(string Name, Bitmap Image);
