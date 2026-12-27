using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>统一生成表格边线笔画；不依赖浏览器、Skia或Office，不按线段长度展开海量短划线。</summary>
public static class TableBorderGeometry
{
    private static readonly ReportBorderLines[] Edges = [ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom];

    /// <summary>将毫米矩形与96DPI像素线宽转换为同一输出坐标，保留逐边覆盖、图案和双线角点。</summary>
    /// <param name="bounds">页面坐标中的毫米矩形，不得把像素矩形直接传入。</param>
    /// <param name="component">表格基础样式。</param>
    /// <param name="cell">单元格样式快照，不会被改写。</param>
    /// <param name="unitsPerMillimeter">输出单位/毫米，如SVG和PNG使用96/25.4，PDF使用72/25.4。</param>
    /// <returns>独立只读笔画；未定义Custom图案、非法几何或无法容纳双线时明确失败。</returns>
    public static IReadOnlyList<TableBorderStroke> Create(LayoutRectangle bounds, LayoutComponent component, TableLayoutCell cell, double unitsPerMillimeter)
    {
        if (!double.IsFinite(unitsPerMillimeter) || unitsPerMillimeter <= 0
            || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top)
            || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || bounds.Width < 0 || bounds.Height < 0)
            throw new ReportLayoutException("边线矩形及输出比例必须为有限合法值。");
        // 能力检查与旧实线Resolve入口分离；只有接入本几何的绘制端可以消费非实线。
        var sides = Edges.Select(edge => TableCellBorderResolver.ResolveForGeometry(component, cell, edge)).ToArray();
        double x = bounds.Left * unitsPerMillimeter, y = bounds.Top * unitsPerMillimeter;
        double right = bounds.Right * unitsPerMillimeter, bottom = bounds.Bottom * unitsPerMillimeter;
        double[] widths = sides.Select(side => side.Width * (unitsPerMillimeter * 25.4 / 96)).ToArray();
        if (new[] { x, y, right, bottom }.Concat(widths).Any(value => !double.IsFinite(value)) || widths.Any(value => value <= 0))
            throw new ReportLayoutException("边线坐标或线宽转换溢出。");
        List<TableBorderStroke> strokes = [];
        for (int index = 0; index < sides.Length; index++)
        {
            var side = sides[index]; if (!side.Visible) continue;
            double w = widths[index];
            if (side.Style == ReportBorderStyle.Custom)
                throw new ReportLayoutException("TABLE_BORDER_STYLE_UNSUPPORTED：Custom未定义可绘制图案，不能推断成实线。");
            bool vertical = index is 0 or 2;
            double fixedAxis = index switch { 0 => x, 1 => y, 2 => right, _ => bottom };
            double start = vertical ? y : x, end = vertical ? bottom : right;
            if (side.Style == ReportBorderStyle.Double)
            {
                int before = vertical ? 1 : 0, after = vertical ? 3 : 2;
                double beforeGap = DoubleVisible(before) ? widths[before] : 0, afterGap = DoubleVisible(after) ? widths[after] : 0;
                if (start + beforeGap > end - afterGap) throw new ReportLayoutException("单元格尺寸不足以容纳双线内侧角点。");
                double outward = index is 0 or 1 ? -w : w;
                Add(fixedAxis + outward, start - beforeGap, end + afterGap, [], 0, true);
                Add(fixedAxis - outward, start + beforeGap, end - afterGap, [], 0, true);
            }
            else
            {
                double[] pattern = LineDashPattern.FromStyle(side.Style).Select(value => value * w).ToArray();
                double cycle = pattern.Sum();
                double phase = cycle == 0 ? 0 : ((start % cycle) + cycle) % cycle;
                Add(fixedAxis, start, end, Array.AsReadOnly(pattern), phase, false);
            }
            void Add(double axis, double first, double last, IReadOnlyList<double> pattern, double phase, bool caps)
            {
                if (!double.IsFinite(axis) || !double.IsFinite(first) || !double.IsFinite(last)
                    || pattern.Any(value => !double.IsFinite(value)) || !double.IsFinite(phase))
                    throw new ReportLayoutException("边线图案或角点转换溢出。");
                strokes.Add(new(vertical ? axis : first, vertical ? first : axis, vertical ? axis : last,
                    vertical ? last : axis, side.Color, w, pattern, phase, caps));
            }
        }
        return strokes.AsReadOnly();
        bool DoubleVisible(int index) => sides[index].Visible && sides[index].Style == ReportBorderStyle.Double;
    }

}
