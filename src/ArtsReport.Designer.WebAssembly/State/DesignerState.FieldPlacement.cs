using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>单击时从可打印区域左上角顺排字段。先保留两毫米间隔，再允许贴边，不挤压或移动旧组件。</summary>
    /// <param name="text">尚未插入的新文本组件，只有定位成功后才会写入画布。</param>
    /// <param name="siblings">当前容器或报表带直接持有的组件，均使用同一局部坐标。</param>
    /// <param name="width">扣除页边距后的区域宽度，单位毫米。</param>
    /// <param name="height">可用高度，单位毫米。</param>
    /// <returns>找到完整可用矩形时返回真。失败时调用方不能创建撤销历史或绑定数据带。</returns>
    private static bool TryPlaceField(TextObject text, IEnumerable<ReportComponent> siblings, double width, double height)
    {
        if (width < 5 || height < 4) return false;
        text.Width = Math.Min(width, text.Width);
        text.Height = Math.Min(height, text.Height);
        var occupied = siblings.Where(item => item.Width > 0 && item.Height > 0).OrderBy(item => item.Left).ToArray();
        foreach (double gap in new[] { 2d, 0d })
        {
            // 可用行只需从顶部或已有组件的下边缘尝试，不按像素扫描整张纸。
            var candidates = occupied.Select(item => item.Top + item.Height + gap).Prepend(0d)
                .Where(y => y >= 0 && y + text.Height <= height).Distinct().Order();
            foreach (double y in candidates)
            {
                double x = 0;
                foreach (var item in occupied)
                {
                    if (item.Top >= y + text.Height + gap || item.Top + item.Height + gap <= y) continue;
                    if (item.Left >= x + text.Width + gap) break;
                    x = Math.Max(x, item.Left + item.Width + gap);
                    if (x + text.Width > width) break;
                }
                if (x + text.Width > width) continue;
                text.Left = x;
                text.Top = y;
                return true;
            }
        }
        return false;
    }
}
