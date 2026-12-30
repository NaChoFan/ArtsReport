using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>按预览使用的同一组图元绘制图表，文字和曲线交给当前画布处理。</summary>
internal static class BoundPlotPainter
{
    /// <summary>把设计像素映射到 PDF 点或图像像素，不重算排名、排序或标签位置。</summary>
    internal static void Draw(DrawingCanvas canvas, SKRect bounds, BoundSeriesPlot plot)
    {
        using var restore = new DrawingState(canvas);
        canvas.ClipRect(bounds);
        canvas.Translate(bounds.Left, bounds.Top);
        canvas.Scale(bounds.Width / (float)plot.Width, bounds.Height / (float)plot.Height);
        using var gradient = plot.ShadeBottom <= plot.ShadeTop ? null : SKShader.CreateLinearGradient(
            new SKPoint(0, (float)plot.ShadeTop), new SKPoint(0, (float)plot.ShadeBottom),
            new SKColor[] { new(0, 0, 0, 99), new(0, 0, 0, 0), new(255, 255, 255, 0), new(255, 255, 255, 138) },
            [0f, .5f, .5f, 1f], SKShaderTileMode.Clamp);
        using var face = SKTypeface.FromFamilyName("Segoe UI");
        using var paint = new SKPaint { IsAntialias = true, Typeface = face };
        foreach (var mark in plot.Marks)
        {
            paint.Shader = null;
            paint.Style = SKPaintStyle.Fill;
            switch (mark)
            {
                case BoundSeriesPlot.Shape shape:
                    using (var path = SKPath.ParseSvgPathData(shape.Path))
                    {
                        if (path is null) break;
                        if (shape.Shaded && canvas.IsPrinting && gradient is not null)
                        {
                            using var state = new DrawingState(canvas);
                            canvas.ClipPath(path, SKClipOperation.Intersect);
                            canvas.RotateDegrees(90);
                            float top = (float)plot.ShadeTop, bottom = (float)plot.ShadeBottom, middle = (top + bottom) / 2;
                            SkiaShapeFill.DrawBands(canvas, new(top, -(float)plot.Width, middle, 0), new(0, 0, 0, 99), new(0, 0, 0, 0), 48);
                            SkiaShapeFill.DrawBands(canvas, new(middle, -(float)plot.Width, bottom, 0), new(255, 255, 255, 0), new(255, 255, 255, 138), 48);
                            break;
                        }
                        paint.Color = SKColor.Parse(shape.Color);
                        if (shape.Shaded) paint.Shader = gradient;
                        if (shape.Stroke > 0)
                        {
                            paint.Style = SKPaintStyle.Stroke;
                            paint.StrokeWidth = (float)shape.Stroke;
                        }
                        canvas.DrawPath(path, paint);
                    }
                    break;
                case BoundSeriesPlot.Bar bar:
                    paint.Color = SKColor.Parse(bar.Color);
                    canvas.DrawRect((float)bar.X, (float)bar.Y, (float)bar.Width, (float)bar.Height, paint);
                    break;
                case BoundSeriesPlot.Caption text:
                    paint.Color = SKColors.Black;
                    paint.TextAlign = text.Align switch { "end" => SKTextAlign.Right, "middle" => SKTextAlign.Center, _ => SKTextAlign.Left };
                    paint.TextSize = (float)text.Size;
                    canvas.DrawText(text.Text, (float)text.X, (float)text.Y, paint);
                    break;
            }
        }
    }
}
