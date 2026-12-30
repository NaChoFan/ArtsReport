using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>将原生打印和位图导出的渐变、阴影线限制在实际闭合轮廓内部。</summary>
internal static class SkiaShapeFill
{
    /// <summary>在目标单位中绘制填充，笔画留给调用端。普通单色沿用原始颜色和透明度。</summary>
    internal static void Draw(DrawingCanvas canvas, SKRect bounds, SKPath path, ShapeLayoutContent shape, SKPaint paint, float pixel)
    {
        if (shape.Kind == ShapeKind.Polyline || bounds.Width <= 0 || bounds.Height <= 0) return;
        if (shape.FillPattern is not { } pattern)
        {
            if (shape.FillColor is not null) canvas.DrawPath(path, paint);
            return;
        }

        using var restore = new DrawingState(canvas);
        canvas.ClipPath(path, SKClipOperation.Intersect, true);
        string first = ShapeSvgFill.Color(shape.FillColor, "#000000"), last = ShapeSvgFill.Color(pattern.EndColor, "#FFFFFF");
        using SKPaint brush = new() { IsAntialias = true };
        if (pattern.Kind is ShapeFillPatternKind.BackwardDiagonal or ShapeFillPatternKind.ForwardDiagonal)
        {
            brush.Color = SKColor.Parse(last);
            canvas.DrawRect(bounds, brush);
            brush.Color = SKColor.Parse(first);
            brush.Style = SKPaintStyle.Stroke;
            brush.StrokeWidth = pixel;
            bool rising = pattern.Kind == ShapeFillPatternKind.BackwardDiagonal;
            float step = 8 * pixel;
            int count = (int)Math.Ceiling((bounds.Width + bounds.Height) / step);
            for (int i = 0; i <= count; i++)
            {
                float x = bounds.Left + i * step;
                canvas.DrawLine(x, rising ? bounds.Top : bounds.Bottom, x - bounds.Height, rising ? bounds.Bottom : bounds.Top, brush);
            }
            return;
        }

        canvas.Translate(bounds.Left, bounds.Top);
        canvas.Scale(bounds.Width / 100, bounds.Height / 100);
        if (canvas.IsPrinting)
        {
            // 设备只接收路径，按原有色标在裁剪区内绘制同心圆或沿渐变轴的色带。
            canvas.Translate(50, 50);
            if (pattern.Kind == ShapeFillPatternKind.PathGradient)
            {
                SKColor start = SKColor.Parse(first), end = SKColor.Parse(last);
                for (int i = 256; i > 0; i--)
                {
                    brush.Color = Blend(start, end, (i - 1) / 255f);
                    canvas.DrawCircle(0, 0, MathF.Sqrt(5000) * i / 256, brush);
                }
                return;
            }
            var (dx, dy) = ShapeSvgFill.Axis(pattern.Angle);
            float radius = (float)Math.Sqrt(dx * dx + dy * dy);
            canvas.RotateDegrees((float)(Math.Atan2(dy, dx) * 180 / Math.PI));
            var stops = ShapeSvgFill.Stops(first, last, pattern);
            for (int i = 1; i < stops.Count; i++)
            {
                var a = stops[i - 1];
                var b = stops[i];
                float start = radius * (2 * (float)a.Offset - 1);
                float length = radius * 2 * (float)(b.Offset - a.Offset);
                DrawBands(canvas, new(start, -72, start + length, 72), SKColor.Parse(a.Color), SKColor.Parse(b.Color), 12);
            }
            return;
        }
        using SKShader shader = CreateGradient(pattern, first, last);
        brush.Shader = shader;
        canvas.DrawRect(0, 0, 100, 100, brush);
    }

    /// <summary>将线性渐变绘制为连续的矢量色带，仍由外层轮廓裁剪。</summary>
    internal static void DrawBands(DrawingCanvas canvas, SKRect bounds, SKColor start, SKColor end, int count)
    {
        using SKPaint brush = new();
        float width = bounds.Width / count;
        for (int i = 0; i < count; i++)
        {
            brush.Color = Blend(start, end, (i + .5f) / count);
            canvas.DrawRect(bounds.Left + width * i, bounds.Top, width, bounds.Height, brush);
        }
    }

    private static SKColor Blend(SKColor start, SKColor end, float t)
    {
        byte Mix(byte a, byte b) => (byte)MathF.Round(a + (b - a) * t);
        return new(Mix(start.Red, end.Red), Mix(start.Green, end.Green), Mix(start.Blue, end.Blue), Mix(start.Alpha, end.Alpha));
    }

    private static SKShader CreateGradient(ShapeFillPattern pattern, string first, string last)
    {
        if (pattern.Kind == ShapeFillPatternKind.PathGradient)
            return SKShader.CreateRadialGradient(new SKPoint(50, 50), MathF.Sqrt(5000),
                new[] { SKColor.Parse(first), SKColor.Parse(last) }, [0f, 1f], SKShaderTileMode.Clamp);
        var (dx, dy) = ShapeSvgFill.Axis(pattern.Angle);
        var stops = ShapeSvgFill.Stops(first, last, pattern);
        return SKShader.CreateLinearGradient(new SKPoint(50 - (float)dx, 50 - (float)dy), new SKPoint(50 + (float)dx, 50 + (float)dy),
            stops.Select(s => SKColor.Parse(s.Color)).ToArray(), stops.Select(s => (float)s.Offset).ToArray(), SKShaderTileMode.Clamp);
    }

    /// <summary>每格边框按实际笔宽计算点划节奏。</summary>
    internal static SKPathEffect? CellBorder(ReportBorderStyle style, float width) =>
        style is ReportBorderStyle.Dash or ReportBorderStyle.Dot or ReportBorderStyle.DashDot or ReportBorderStyle.DashDotDot
            ? SKPathEffect.CreateDash(LineDashPattern.FromStyle(style).Select(n => (float)(n * width)).ToArray(), 0)
            : null;
}
