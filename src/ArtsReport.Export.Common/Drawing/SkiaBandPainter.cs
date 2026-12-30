using ArtsReport.Core;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>在绘制组件前为 PDF 和打印位图绘制同一报表带的底色及外框，不改变内容区和画布原点。</summary>
public static class SkiaBandPainter
{
    /// <summary>按实际落页矩形绘制填充，再应用共享边线几何。未配置的带不产生任何绘图指令。</summary>
    /// <param name="canvas">由输出端管理的画布，已按当前页面应用裁剪。</param>
    /// <param name="band">含最终颜色和边线设置的布局带。</param>
    /// <param name="unitsPerInch">每英寸的画布坐标单位数，PDF 使用 72，像素画布使用 96。</param>
    public static void Draw(SKCanvas canvas, LayoutBand band, double unitsPerInch)
        => Draw((DrawingCanvas)canvas, band, unitsPerInch);

    /// <summary>绘制到共享的布局画布。</summary>
    internal static void Draw(DrawingCanvas canvas, LayoutBand band, double unitsPerInch)
    {
        ArgumentNullException.ThrowIfNull(band);
        double scale = unitsPerInch / 25.4;
        if (!string.IsNullOrWhiteSpace(band.Background) && SKColor.TryParse(band.Background, out SKColor color))
        {
            using SKPaint fill = new() { Color = color, Style = SKPaintStyle.Fill };
            LayoutRectangle area = band.Bounds;
            canvas.DrawRect(new SKRect((float)(area.Left * scale), (float)(area.Top * scale),
                (float)(area.Right * scale), (float)(area.Bottom * scale)), fill);
        }
        if (band.BorderLines != ReportBorderLines.None)
            SkiaTableBorderPainter.Draw(canvas, TableBorderGeometry.CreateForBand(band, scale), unitsPerInch / 96);
    }
}
