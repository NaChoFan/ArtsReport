using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace ArtsReport.Desktop.ProductTests.Printing;

/// <summary>直接检查打印分页器交给 WPF 的图形树，保留每个图形的类型与实际纸面位置。</summary>
internal static class PrintPageDrawings
{
    /// <summary>从纸张边界开始，读取页面中的可见绘制指令，不访问打印机或将图形转成图片。</summary>
    /// <param name="page">尚未释放的打印页。</param>
    /// <returns>按绘制顺序排列的图形及其以 1/96 英寸为单位的可见包围框。</returns>
    internal static IEnumerable<(Drawing Item, Rect Bounds)> Read(DocumentPage page) =>
        ReadGroup(((DrawingVisual)page.Visual).Drawing, Matrix.Identity, new Rect(page.Size));

    /// <summary>沿图形树累积局部变换，按矩形裁剪的交集核对物理位置及断打留白。</summary>
    /// <param name="group">当前变换或裁剪指令形成的图形组。</param>
    /// <param name="parent">上层坐标系到纸面的变换。</param>
    /// <param name="clip">祖先图形组在纸面上的共同可见区域。</param>
    /// <returns>本组中有可见面积的叶子节点，保留其中的图像和路径类型。</returns>
    private static IEnumerable<(Drawing Item, Rect Bounds)> ReadGroup(DrawingGroup group, Matrix parent, Rect clip)
    {
        var matrix = (group.Transform?.Value ?? Matrix.Identity) * parent;
        if (group.ClipGeometry is { } mask) clip.Intersect(Rect.Transform(mask.Bounds, matrix));
        foreach (var item in group.Children)
        {
            if (item is DrawingGroup nested)
            {
                foreach (var child in ReadGroup(nested, matrix, clip)) yield return child;
                continue;
            }
            var bounds = Rect.Intersect(clip, Rect.Transform(item.Bounds, matrix));
            if (!bounds.IsEmpty) yield return (item, bounds);
        }
    }
}
