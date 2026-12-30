using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ArtsReport.Export.Common;
using SkiaSharp;

namespace FastReport.Printing;

/// <summary>将单页打印指令写入 WPF 图形树，路径和裁剪保持矢量，只有报表中的图片需要复制像素。</summary>
/// <param name="drawing">由分页器打开并负责关闭的绘图上下文，已设置磅到设备无关单位的变换。</param>
internal sealed class WpfPrintSurface(DrawingContext drawing) : IPrintSurface
{
    private readonly Stack<int> _savedDepths = new();
    private readonly Dictionary<uint, BitmapSource> _images = new();
    private int _depth;

    /// <summary>记下当前图形栈深度，允许嵌套组件在同一次保存后依次设置多个变换和裁剪。</summary>
    public void Save() => _savedDepths.Push(_depth);

    /// <summary>撤销上次保存后的所有 WPF 图形状态，保留分页器设置的根变换。</summary>
    /// <exception cref="InvalidOperationException">绘制方没有与之配对的保存操作。</exception>
    public void Restore()
    {
        int saved = _savedDepths.Pop();
        while (_depth > saved)
        {
            drawing.Pop();
            _depth--;
        }
    }

    /// <summary>相对于当前坐标系移动后续图形的原点。</summary>
    /// <param name="x">向右的物理磅数。</param>
    /// <param name="y">向下的物理磅数。</param>
    public void Translate(float x, float y) => PushTransform(new TranslateTransform(x, y));

    /// <summary>以当前原点为中心缩放后续图形，保留负比例表示的翻转。</summary>
    /// <param name="x">水平方向比例。</param>
    /// <param name="y">垂直方向比例。</param>
    public void Scale(float x, float y) => PushTransform(new ScaleTransform(x, y));

    /// <summary>在纵轴向下的纸面坐标系中绕当前原点旋转。</summary>
    /// <param name="degrees">顺时针为正的角度值。</param>
    public void Rotate(float degrees) => PushTransform(new RotateTransform(degrees));

    /// <summary>将后续输出限制在给定路径和当前裁剪区域的交集内。</summary>
    /// <param name="path">由调用方持有的临时路径，返回后可以释放。</param>
    public void Clip(SKPath path)
    {
        drawing.PushClip(CreateGeometry(path));
        _depth++;
    }

    /// <summary>按原路径的填充规则输出字形、线条轮廓及色块，保留透明度。</summary>
    /// <param name="path">仅在本次调用有效的图形轮廓。</param>
    /// <param name="color">未预乘的填充颜色。</param>
    public void Fill(SKPath path, SKColor color)
    {
        if (color.Alpha == 0) return;
        var brush = new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
        brush.Freeze();
        drawing.DrawGeometry(brush, null, CreateGeometry(path));
    }

    /// <summary>将报表自带的图片绘制到指定位置。同一页平铺共用冻结的像素副本，透明度仅影响本张图片。</summary>
    /// <param name="image">由调用方管理的原始图片，不持有其原生句柄。</param>
    /// <param name="bounds">当前坐标系中的目标矩形，单位为磅。</param>
    /// <param name="opacity">附加不透明度，零表示不可见，255 表示保留原像素透明度。</param>
    public void DrawImage(SKImage image, SKRect bounds, byte opacity)
    {
        if (opacity == 0 || bounds.Width <= 0 || bounds.Height <= 0) return;
        if (!_images.TryGetValue(image.UniqueId, out var source))
        {
            source = CopyImage(image);
            _images.Add(image.UniqueId, source);
        }
        if (opacity != byte.MaxValue) drawing.PushOpacity(opacity / 255d);
        try { drawing.DrawImage(source, new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height)); }
        finally { if (opacity != byte.MaxValue) drawing.Pop(); }
    }

    /// <summary>按调用顺序叠加不可变的变换，并让下一次恢复操作能够逐层撤销。</summary>
    /// <param name="transform">本次打印指令对应的局部坐标变换。</param>
    private void PushTransform(Transform transform)
    {
        transform.Freeze();
        drawing.PushTransform(transform);
        _depth++;
    }

    /// <summary>把各子路径写为紧凑的 WPF 几何数据，保留曲线及字形空洞。</summary>
    /// <param name="path">绘制器提供的填充或裁剪路径。</param>
    /// <returns>独立于原生路径生命周期的冻结几何图形。</returns>
    /// <exception cref="NotSupportedException">传入无边界反向路径，不能直接用有限几何体表示。</exception>
    private static StreamGeometry CreateGeometry(SKPath path)
    {
        if (path.FillType is SKPathFillType.InverseEvenOdd or SKPathFillType.InverseWinding)
            throw new NotSupportedException("WPF 打印需要在页面范围内确定反向轮廓。");
        var geometry = new StreamGeometry
        {
            FillRule = path.FillType == SKPathFillType.EvenOdd ? FillRule.EvenOdd : FillRule.Nonzero
        };
        using (var output = geometry.Open())
        {
            // 填充和裁剪会隐式闭合开放轮廓，WPF 需在每段起笔时声明闭合。
            PrintPath.Visit(path,
                p => output.BeginFigure(new Point(p.X, p.Y), true, true),
                p => output.LineTo(new Point(p.X, p.Y), true, false),
                (a, b, end) => output.BezierTo(new Point(a.X, a.Y), new Point(b.X, b.Y), new Point(end.X, end.Y), true, false),
                static () => { });
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>以 WPF 预乘 BGRA 格式复制单张图片，不按纸张尺寸或打印机分辨率重新采样。</summary>
    /// <param name="image">可读取像素的原始报表图片。</param>
    /// <returns>原始像素宽高不变、可供 XPS 写入器延迟访问的图片。</returns>
    /// <exception cref="InvalidOperationException">无法取得图片像素时中止打印，避免悄悄漏图。</exception>
    private static BitmapSource CopyImage(SKImage image)
    {
        using var pixels = new SKBitmap(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (!image.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0))
            throw new InvalidOperationException("无法读取报表图片的打印像素。");
        var source = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Pbgra32, null,
            pixels.GetPixels(), pixels.ByteCount, pixels.RowBytes);
        source.Freeze();
        return source;
    }
}
