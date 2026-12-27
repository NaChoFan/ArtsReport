using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>复用共享实线几何，记录绘图组件选择性边框及实际写出笔画的墨迹占用，不更改内容视口。</summary>
internal sealed class OdsComponentBorderPlan
{
    private readonly IReadOnlyList<TableBorderStroke> _strokes;

    /// <summary>保存本次规划结果；范围含组件原范围和已量化的平端边线墨迹。</summary>
    private OdsComponentBorderPlan(LayoutRectangle bounds, IReadOnlyList<TableBorderStroke> strokes) { Bounds = bounds; _strokes = strokes; }

    /// <summary>获取供后置原生格重叠检查使用的保守毫米范围，不能用作模块绘制范围。</summary>
    internal LayoutRectangle Bounds { get; }

    /// <summary>普通组件没有图案边框字段；通过显式实线单元格快照复用几何和96dpi线宽规范，不扩张模型。</summary>
    /// <param name="component">最终四边掩码、颜色及像素线宽。</param>
    /// <param name="bounds">已由绘图入口验证的有限毫米范围。</param>
    /// <returns>无边线时保持原占用；有效边线计划含完整笔画。</returns>
    /// <exception cref="ReportRenderingException">未知标志、无效颜色、写出精度不足或墨迹溢出。</exception>
    internal static OdsComponentBorderPlan Create(LayoutComponent component, LayoutRectangle bounds)
    {
        if ((component.BorderLines & ~ReportBorderLines.All) != 0)
            throw new ReportRenderingException("ODS组件边框包含未知边线标志。");
        if (component.BorderLines == ReportBorderLines.None) return new(bounds, []);
        if (!SKColor.TryParse(component.BorderColor, out SKColor color))
            throw new ReportRenderingException("ODS组件边框颜色无效。");
        IReadOnlyList<TableBorderStroke> strokes = TableBorderGeometry.Create(bounds, component,
            new() { BorderLines = component.BorderLines, BorderStyle = ReportBorderStyle.Solid }, 1);
        double left = bounds.Left, top = bounds.Top, right = bounds.Right, bottom = bounds.Bottom;
        foreach (TableBorderStroke stroke in strokes)
        {
            if (stroke.Width < .000002)
                throw new ReportRenderingException("ODS组件边框线宽低于当前毫米精度，不能输出零宽发丝线。");
            // 全透明仍保留可编辑边线，但没有向外可见墨迹；非零alpha不跳过。
            if (color.Alpha == 0) continue;
            // 与XML实际六位毫米一致，避免舍入后的笔画超出占用而盖住后置原生文字。
            double x1 = Quantized(stroke.X1), y1 = Quantized(stroke.Y1), x2 = Quantized(stroke.X2), y2 = Quantized(stroke.Y2);
            double horizontalHalf = x1 == x2 ? Quantized(stroke.Width) / 2 : 0;
            double verticalHalf = y1 == y2 ? Quantized(stroke.Width) / 2 : 0;
            left = Math.Min(left, Math.Min(x1, x2) - horizontalHalf); right = Math.Max(right, Math.Max(x1, x2) + horizontalHalf);
            top = Math.Min(top, Math.Min(y1, y2) - verticalHalf); bottom = Math.Max(bottom, Math.Max(y1, y2) + verticalHalf);
        }
        if (new[] { left, top, right, bottom, right - left, bottom - top }.Any(value => !double.IsFinite(value)))
            throw new ReportRenderingException("ODS组件边框墨迹范围溢出。");
        return new(new(left, top, right - left, bottom - top), strokes);
    }

    /// <summary>最后追加各条原生平端实线，不给所选边闭合路径或添加组内层序。</summary>
    /// <param name="group">已经包含内容的绘图群组。</param>
    /// <param name="styles">本次工作簿样式目录。</param>
    /// <param name="token">每条笔画之间检查取消。</param>
    internal void AppendTo(XElement group, OdsStyleCatalog styles, CancellationToken token)
    {
        foreach (TableBorderStroke stroke in _strokes)
        {
            token.ThrowIfCancellationRequested();
            group.Add(new XElement(Draw + "line", new XAttribute(Draw + "style-name", styles.BarcodeBorder(stroke)),
                new XAttribute(Svg + "x1", N(stroke.X1) + "mm"), new XAttribute(Svg + "y1", N(stroke.Y1) + "mm"),
                new XAttribute(Svg + "x2", N(stroke.X2) + "mm"), new XAttribute(Svg + "y2", N(stroke.Y2) + "mm")));
        }
    }

    /// <summary>以最终XML使用的毫米精度计算墨迹，保持区域检查与实际输出一致。</summary>
    private static double Quantized(double value) => double.Parse(N(value), CultureInfo.InvariantCulture);
}
