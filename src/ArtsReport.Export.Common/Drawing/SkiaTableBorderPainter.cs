using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>PDF与PNG共用的表格笔画适配器；几何、图案和相位来自Layout，不重复解释边线样式。</summary>
public static class SkiaTableBorderPainter
{
    /// <summary>绘制已转换到当前画布单位的笔画；不进行额外毫米/像素转换。</summary>
    /// <param name="canvas">调用方管理生命周期的画布。</param>
    /// <param name="strokes">共享几何生成的只读笔画。</param>
    /// <param name="legacyPixelWidth">当前画布一个96DPI像素的宽度；仅旧实线超出单精度时保留历史回退，不用于双线/图案降级。</param>
    public static void Draw(SKCanvas canvas, IReadOnlyList<TableBorderStroke> strokes, double legacyPixelWidth = 1)
        => Draw((DrawingCanvas)canvas, strokes, legacyPixelWidth);

    /// <summary>绘制到共享的布局画布。</summary>
    internal static void Draw(DrawingCanvas canvas, IReadOnlyList<TableBorderStroke> strokes, double legacyPixelWidth = 1)
    {
        ArgumentNullException.ThrowIfNull(strokes);
        foreach (TableBorderStroke stroke in strokes)
        {
            bool legacySolid = stroke.DashPattern.Count == 0 && !stroke.SquareCaps;
            float width = legacySolid && stroke.Width > float.MaxValue ? F(legacyPixelWidth) : F(stroke.Width);
            if (legacySolid) width = Math.Max(.2f, width);
            if (width <= 0) throw new ReportLayoutException("边线宽度低于Skia可表达范围。");
            float[] pattern = stroke.DashPattern.Select(F).ToArray();
            if (pattern.Any(value => value <= 0)) throw new ReportLayoutException("边线图案低于Skia可表达范围。");
            using SKPathEffect? effect = stroke.DashPattern.Count == 0 ? null
                : SKPathEffect.CreateDash(pattern, F(stroke.DashOffset));
            if (pattern.Length > 0 && effect is null) throw new ReportLayoutException("Skia不能创建边线图案，已拒绝实线回退。");
            using SKPaint paint = new()
            {
                Color = SKColor.TryParse(stroke.Color, out SKColor color) ? color : SKColors.Black,
                Style = SKPaintStyle.Stroke, StrokeWidth = width, IsAntialias = true, PathEffect = effect,
                StrokeCap = stroke.SquareCaps ? SKStrokeCap.Square : SKStrokeCap.Butt,
            };
            canvas.DrawLine(F(stroke.X1), F(stroke.Y1), F(stroke.X2), F(stroke.Y2), paint);
        }
    }

    private static float F(double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > float.MaxValue) throw new ReportLayoutException("边线数值超出Skia可表达范围。");
        return (float)value;
    }
}
