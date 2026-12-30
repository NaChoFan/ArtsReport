using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>布局绘制的两种目标。导出沿用 Skia 画布，打印向设备发送路径和源图片，不分配纸张大小的像素缓冲区。</summary>
internal readonly struct DrawingCanvas
{
    private readonly SKCanvas? _canvas;
    private readonly IPrintSurface? _printer;

    /// <summary>以当前导出画布为目标，画布的生命周期由调用方管理。</summary>
    public static implicit operator DrawingCanvas(SKCanvas canvas) => new(canvas);
    private DrawingCanvas(SKCanvas canvas) => _canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));

    /// <summary>借用当前打印页的设备。</summary>
    internal DrawingCanvas(IPrintSurface printer) => _printer = printer ?? throw new ArgumentNullException(nameof(printer));

    /// <summary>是否需要发送与设备无关的矢量轮廓。</summary>
    internal bool IsPrinting => _printer is not null;

    /// <summary>导出专用的原生画布，用于字体子集和链接注解。</summary>
    internal SKCanvas Skia => _canvas ?? throw new InvalidOperationException("打印设备没有 Skia 导出画布。");

    /// <summary>保存变换和裁剪。</summary>
    internal void Save()
    {
        if (_printer is null) Skia.Save(); else _printer.Save();
    }

    /// <summary>恢复变换和裁剪。</summary>
    internal void Restore()
    {
        if (_printer is null) Skia.Restore(); else _printer.Restore();
    }

    /// <summary>平移绘制原点。</summary>
    internal void Translate(float x, float y)
    {
        if (_printer is null) Skia.Translate(x, y); else _printer.Translate(x, y);
    }

    /// <summary>缩放当前坐标系。</summary>
    internal void Scale(float x, float y)
    {
        if (_printer is null) Skia.Scale(x, y); else _printer.Scale(x, y);
    }

    /// <summary>绕指定中心旋转，默认使用当前原点。</summary>
    internal void RotateDegrees(float degrees, float x = 0, float y = 0)
    {
        if (_printer is null) { Skia.RotateDegrees(degrees, x, y); return; }
        if (degrees == 0) return;
        if (x != 0 || y != 0) _printer.Translate(x, y);
        _printer.Rotate(degrees);
        if (x != 0 || y != 0) _printer.Translate(-x, -y);
    }

    /// <summary>限制绘图区域到当前矩形。</summary>
    internal void ClipRect(SKRect bounds)
    {
        if (_printer is null) { Skia.ClipRect(bounds); return; }
        using SKPath path = new();
        path.AddRect(bounds);
        _printer.Clip(path);
    }

    /// <summary>以图形或图片轮廓进一步限制绘制范围。</summary>
    internal void ClipPath(SKPath path, SKClipOperation operation, bool antialias = false)
    {
        if (_printer is null) { Skia.ClipPath(path, operation, antialias); return; }
        if (operation != SKClipOperation.Intersect) throw new NotSupportedException("打印裁剪只接受交集。");
        _printer.Clip(path);
    }

    /// <summary>保留原始填充规则，把虚线、端点、连接和模拟粗体展开为设备无关的轮廓。</summary>
    internal void DrawPath(SKPath path, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawPath(path, paint); return; }
        if (paint.Color.Alpha == 0 || path.IsEmpty) return;
        if (paint.Style == SKPaintStyle.Fill) { _printer.Fill(path, paint.Color); return; }
        using SKPath outline = paint.GetFillPath(path);
        if (!outline.IsEmpty) _printer.Fill(outline, paint.Color);
    }

    /// <summary>按线宽绘制直线，Skia 的直线指令不区分填充和描边模式。</summary>
    internal void DrawLine(SKPoint start, SKPoint end, SKPaint paint) => DrawLine(start.X, start.Y, end.X, end.Y, paint);

    /// <summary>按起止坐标绘制直线，零宽发丝线使用细笔画。</summary>
    internal void DrawLine(float x1, float y1, float x2, float y2, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawLine(x1, y1, x2, y2, paint); return; }
        using SKPath path = new();
        path.MoveTo(x1, y1);
        path.LineTo(x2, y2);
        if (paint.Style == SKPaintStyle.Stroke && paint.StrokeWidth > 0) { DrawPath(path, paint); return; }
        using var stroke = paint.Clone();
        stroke.Style = SKPaintStyle.Stroke;
        if (stroke.StrokeWidth <= 0) stroke.StrokeWidth = 0.1f;
        DrawPath(path, stroke);
    }

    /// <summary>绘制指定宽高的矩形。</summary>
    internal void DrawRect(float x, float y, float width, float height, SKPaint paint)
        => DrawRect(SKRect.Create(x, y, width, height), paint);

    /// <summary>绘制矩形背景、边框和条码模块。</summary>
    internal void DrawRect(SKRect bounds, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawRect(bounds, paint); return; }
        using SKPath path = new();
        path.AddRect(bounds);
        DrawPath(path, paint);
    }

    /// <summary>绘制圆形标记。</summary>
    internal void DrawCircle(SKPoint center, float radius, SKPaint paint) => DrawCircle(center.X, center.Y, radius, paint);

    /// <summary>按中心点绘制圆。</summary>
    internal void DrawCircle(float x, float y, float radius, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawCircle(x, y, radius, paint); return; }
        DrawOval(new(x - radius, y - radius, x + radius, y + radius), paint);
    }

    /// <summary>绘制椭圆。</summary>
    internal void DrawOval(SKRect bounds, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawOval(bounds, paint); return; }
        using SKPath path = new();
        path.AddOval(bounds);
        DrawPath(path, paint);
    }

    /// <summary>绘制饼图扇区，整圈单独按椭圆处理。</summary>
    internal void DrawArc(SKRect bounds, float start, float sweep, bool useCenter, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawArc(bounds, start, sweep, useCenter, paint); return; }
        if (Math.Abs(sweep) >= 360) { DrawOval(bounds, paint); return; }
        using SKPath path = new();
        if (useCenter) path.MoveTo(bounds.MidX, bounds.MidY);
        path.ArcTo(bounds, start, sweep, !useCenter);
        if (useCenter) path.Close();
        DrawPath(path, paint);
    }

    /// <summary>水印和图表标签沿原画笔度量绘制。普通文字和富文本由整形器直接提供字形。</summary>
    internal void DrawText(string text, float x, float y, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawText(text, x, y, paint); return; }
        using SKPath path = paint.GetTextPath(text, x, y);
        DrawPath(path, paint);
    }

    /// <summary>绘制图片水印，不改变原始分辨率。</summary>
    internal void DrawBitmap(SKBitmap bitmap, SKRect bounds, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawBitmap(bitmap, bounds, paint); return; }
        using var image = SKImage.FromBitmap(bitmap);
        DrawImage(image, bounds, paint);
    }

    /// <summary>图片只按源图尺寸进行灰度处理，缩放和旋转交给目标设备。</summary>
    internal void DrawImage(SKImage image, SKRect bounds, SKPaint paint)
    {
        if (_printer is null) { Skia.DrawImage(image, bounds, paint); return; }
        if (paint.ColorFilter is null) { _printer.DrawImage(image, bounds, paint.Color.Alpha); return; }
        using var source = SKSurface.Create(new SKImageInfo(image.Width, image.Height));
        source.Canvas.Clear(SKColors.Transparent);
        source.Canvas.DrawImage(image, 0, 0, paint);
        using SKImage filtered = source.Snapshot();
        _printer.DrawImage(filtered, bounds, 255);
    }
}
