using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>每个输出的颜色和物理单位；PDF使用磅，PNG使用96DPI像素，不把相同数值误当相同物理高度。</summary>
internal readonly record struct SkiaBarcodePaintStyle(SKColor Color, float UnitsPerPoint);

/// <summary>直接绘制已准备黑白模块，不重新编码/取数；PNG与PDF共享几何，说明文字仍交给原字体管线。</summary>
internal static class SkiaBarcodePainter
{
    /// <summary>绘制模块并返回可选说明文字区域；二维码等比居中，极矮条码不产生倒置矩形。</summary>
    internal static SKRect? DrawModules(DrawingCanvas canvas, SKRect bounds, BarcodeLayoutContent barcode, SkiaBarcodePaintStyle style)
    {
        BarcodeDrawingGeometry geometry = new(barcode, bounds.Width, bounds.Height, style.UnitsPerPoint);
        if (barcode.Modules.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0) return null;
        using SKPaint paint = new() { Color = style.Color, Style = SKPaintStyle.Fill, IsAntialias = false };
        canvas.Save();
        try
        {
            canvas.ClipRect(bounds);
            foreach (BarcodeModuleRectangle rect in geometry.Rectangles())
                canvas.DrawRect(new SKRect(bounds.Left + (float)rect.Left, bounds.Top + (float)rect.Top,
                    bounds.Left + (float)(rect.Left + rect.Width), bounds.Top + (float)(rect.Top + rect.Height)), paint);
            return geometry.CaptionHeight > 0 ? new SKRect(bounds.Left, bounds.Top + (float)geometry.CaptionTop, bounds.Right, bounds.Bottom) : null;
        }
        finally { canvas.Restore(); }
    }
}
