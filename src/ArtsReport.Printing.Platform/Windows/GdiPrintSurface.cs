using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using SkiaSharp;

namespace ArtsReport.Printing.Platform;

/// <summary>把报表的字形、线条和图形轮廓交给打印机的 GDI+ 图形上下文。图像只读取图片组件自身的像素。</summary>
/// <param name="graphics">借用当前页的绘图设备，生命周期由打印控制器管理。</param>
[SupportedOSPlatform("windows")]
internal sealed class GdiPrintSurface(Graphics graphics) : IPrintSurface
{
    private readonly Stack<GraphicsState> _states = new();

    /// <summary>以纸张左上角为原点绘制当前物理页。布局已包含报表边距，设备原点只扣除驱动的不可打印区域。</summary>
    /// <param name="graphics">当前 PrintPage 回调提供的设备上下文。</param>
    /// <param name="page">按打印用途筛选过的物理页。</param>
    /// <param name="hardMarginX">左侧硬边距，单位为百分之一英寸。</param>
    /// <param name="hardMarginY">顶部硬边距，单位为百分之一英寸。</param>
    internal static void DrawPage(Graphics graphics, ReportLayoutPage page, float hardMarginX, float hardMarginY)
    {
        var state = graphics.Save();
        try
        {
            const float pointsPerUnit = (float)(ReportUnitConverter.PointsPerInch / 100);
            graphics.PageUnit = GraphicsUnit.Point;
            graphics.PageScale = 1;
            graphics.TranslateTransform(-hardMarginX * pointsPerUnit, -hardMarginY * pointsPerUnit);
            LayoutPagePainter.Draw(new GdiPrintSurface(graphics), page, CancellationToken.None);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    /// <summary>保存当前坐标变换和裁剪区，供嵌套的图片、文字及容器使用。</summary>
    public void Save() => _states.Push(graphics.Save());

    /// <summary>恢复最近一次保存的状态，不影响外层组件的裁剪和位置。</summary>
    public void Restore() => graphics.Restore(_states.Pop());

    /// <summary>在当前坐标系平移，变换顺序与共享绘制逻辑一致。</summary>
    /// <param name="x">水平偏移，单位为磅。</param>
    /// <param name="y">垂直偏移，单位为磅。</param>
    public void Translate(float x, float y) => graphics.TranslateTransform(x, y);

    /// <summary>按组件的局部比例缩放，保留设备的原始分辨率。</summary>
    /// <param name="x">水平方向倍率。</param>
    /// <param name="y">垂直方向倍率。</param>
    public void Scale(float x, float y) => graphics.ScaleTransform(x, y);

    /// <summary>围绕当前原点旋转绘图坐标系。</summary>
    /// <param name="degrees">顺时针旋转角度，单位为度。</param>
    public void Rotate(float degrees) => graphics.RotateTransform(degrees);

    /// <summary>将轮廓与上层裁剪相交，反向路径则排除内部区域。</summary>
    /// <param name="path">当前局部坐标系中的借用路径。</param>
    public void Clip(SKPath path)
    {
        using var outline = CreatePath(path);
        bool inverse = path.FillType is SKPathFillType.InverseEvenOdd or SKPathFillType.InverseWinding;
        if (outline.PointCount != 0)
            graphics.SetClip(outline, inverse ? CombineMode.Exclude : CombineMode.Intersect);
        else if (!inverse)
            graphics.SetClip(Rectangle.Empty, CombineMode.Intersect);
    }

    /// <summary>按原填充规则绘制闭合轮廓，保留文字孔洞、描边端点和图形的透明度。</summary>
    /// <param name="path">由排版器给出的字形或组件轮廓，描边已扩展为可填充的区域。</param>
    /// <param name="color">组件自身的颜色和不透明度。</param>
    public void Fill(SKPath path, SKColor color)
    {
        if (color.Alpha == 0) return;
        using var outline = CreatePath(path);
        using var brush = new SolidBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
        if (path.FillType is SKPathFillType.InverseEvenOdd or SKPathFillType.InverseWinding)
        {
            using var region = graphics.Clip;
            if (outline.PointCount != 0) region.Exclude(outline);
            graphics.FillRegion(brush, region);
        }
        else if (outline.PointCount != 0)
        {
            graphics.FillPath(brush, outline);
        }
    }

    /// <summary>按原图尺寸读取预乘 BGRA 像素，直接借给 GDI+ 在目标区域绘制，避免按纸张或设备 DPI 分配缓冲区。</summary>
    /// <param name="image">报表中原有的源图片，由调用方持有。</param>
    /// <param name="bounds">局部坐标系中的绘制区域，单位为磅。</param>
    /// <param name="opacity">与图片原始透明度相乘的组件不透明度，范围为 0 到 255。</param>
    /// <exception cref="InvalidOperationException">无法读取源图像像素。</exception>
    public void DrawImage(SKImage image, SKRect bounds, byte opacity)
    {
        if (opacity == 0 || bounds.IsEmpty) return;
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var pixels = new SKBitmap(info);
        if (!image.ReadPixels(info, pixels.GetPixels(), pixels.RowBytes))
            throw new InvalidOperationException("无法读取报表图片的像素。");

        // Bitmap 只包装原图缓冲区，绘制及释放必须早于 pixels 的释放。
        using var source = new Bitmap(info.Width, info.Height, pixels.RowBytes, PixelFormat.Format32bppPArgb, pixels.GetPixels());
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        if (opacity < byte.MaxValue) attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity / 255f });
        PointF[] corners = [new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top), new(bounds.Left, bounds.Bottom)];
        graphics.DrawImage(source, corners, new RectangleF(0, 0, info.Width, info.Height), GraphicsUnit.Pixel, attributes);
    }

    /// <summary>逐段构造 GDI+ 路径。每次移动都开始独立子路径，防止不相连的字形之间出现连线。</summary>
    /// <param name="path">以磅为单位的轮廓，二次曲线由公共访问器转换为三次曲线。</param>
    /// <returns>调用方负责释放的原生路径，保留原始曲线和闭合标志。</returns>
    internal static GraphicsPath CreatePath(SKPath path)
    {
        var mode = path.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? FillMode.Alternate : FillMode.Winding;
        var result = new GraphicsPath(mode);
        try
        {
            SKPoint current = default;
            PrintPath.Visit(path,
                point => { result.StartFigure(); current = point; },
                point =>
                {
                    result.AddLine(current.X, current.Y, point.X, point.Y);
                    current = point;
                },
                (control1, control2, end) =>
                {
                    result.AddBezier(current.X, current.Y, control1.X, control1.Y, control2.X, control2.Y, end.X, end.Y);
                    current = end;
                },
                result.CloseFigure);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
