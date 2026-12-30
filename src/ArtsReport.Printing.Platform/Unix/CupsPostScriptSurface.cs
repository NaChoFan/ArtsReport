using System.Globalization;
using System.Text;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using SkiaSharp;

namespace ArtsReport.Printing.Platform;

/// <summary>把打印图元写成 PostScript Level 2 指令。字形、线条和形状保留路径，仅原图组件使用图像指令。</summary>
internal sealed class CupsPostScriptSurface : IPrintSurface
{
    private const double PointsPerMillimeter = 72d / 25.4;
    private readonly TextWriter _writer;
    private readonly CancellationToken _token;

    /// <summary>借用一个作业内的 ASCII 输出流，坐标单位为磅，原点在纸张左上角。</summary>
    /// <param name="writer">由作业持有的输出流。</param>
    /// <param name="token">绘制图元和图像行时的取消令牌。</param>
    internal CupsPostScriptSurface(TextWriter writer, CancellationToken token)
    {
        _writer = writer;
        _token = token;
    }

    /// <summary>逐页写入独立的纸张尺寸和绘图状态。正文只写固定运算符、数值和十六进制图像，不拼接模板原文。</summary>
    /// <param name="output">当前作业的私有可写流，由调用方关闭。</param>
    /// <param name="layout">已按打印用途筛选的完整分页布局。</param>
    /// <param name="token">打印作业准备期间的取消令牌。</param>
    internal static void Write(Stream output, ReportLayoutDocument layout, CancellationToken token)
    {
        using var writer = new StreamWriter(output, Encoding.ASCII, 16384, leaveOpen: true) { NewLine = "\n" };
        var surface = new CupsPostScriptSurface(writer, token);
        writer.WriteLine("%!PS-Adobe-3.0");
        writer.WriteLine(FormattableString.Invariant($"%%Pages: {layout.Pages.Count}"));
        writer.WriteLine("%%LanguageLevel: 2");
        writer.WriteLine("%%EndComments");
        for (int index = 0; index < layout.Pages.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var page = layout.Pages[index];
            if (page.Width <= 0 || page.Height <= 0) throw new PrintException("报表打印页面宽高必须为正数。");
            string width = Number(page.Width * PointsPerMillimeter);
            string height = Number(page.Height * PointsPerMillimeter);
            writer.WriteLine(FormattableString.Invariant($"%%Page: {index + 1} {index + 1}"));
            writer.WriteLine("%%BeginPageSetup");
            writer.WriteLine($"<< /PageSize [{width} {height}] >> setpagedevice");
            writer.WriteLine("%%EndPageSetup");
            surface.Save();
            writer.WriteLine($"0 {height} translate 1 -1 scale");
            LayoutPagePainter.Draw(surface, page, token);
            surface.Restore();
            writer.WriteLine("showpage");
        }
        writer.WriteLine("%%EOF");
    }

    /// <inheritdoc />
    public void Save() => _writer.WriteLine("gsave");

    /// <inheritdoc />
    public void Restore() => _writer.WriteLine("grestore");

    /// <inheritdoc />
    public void Translate(float x, float y) => _writer.WriteLine($"{Number(x)} {Number(y)} translate");

    /// <inheritdoc />
    public void Scale(float x, float y) => _writer.WriteLine($"{Number(x)} {Number(y)} scale");

    /// <inheritdoc />
    public void Rotate(float degrees) => _writer.WriteLine($"{Number(degrees)} rotate");

    /// <inheritdoc />
    public void Clip(SKPath path)
    {
        WritePath(path);
        _writer.WriteLine(path.FillType == SKPathFillType.EvenOdd ? "eoclip newpath" : "clip newpath");
    }

    /// <inheritdoc />
    public void Fill(SKPath path, SKColor color)
    {
        if (color.Alpha == 0) return;
        WritePath(path);
        _writer.WriteLine($"{Channel(color.Red, color.Alpha)} {Channel(color.Green, color.Alpha)} {Channel(color.Blue, color.Alpha)} setrgbcolor");
        _writer.WriteLine(path.FillType == SKPathFillType.EvenOdd ? "eofill" : "fill");
    }

    /// <inheritdoc />
    public void DrawImage(SKImage image, SKRect bounds, byte opacity)
    {
        if (opacity == 0 || bounds.IsEmpty) return;
        Save();
        Translate(bounds.Left, bounds.Top);
        Scale(bounds.Width, bounds.Height);
        // 页面已翻转 Y 轴，图像首行直接映射到上缘。超宽图片按像素读取，避免超过 Level 2 字符串长度。
        int chunkSize = image.Width <= 65535 / 3 ? image.Width * 3 : 3;
        _writer.WriteLine(FormattableString.Invariant($"/row {chunkSize} string def"));
        _writer.WriteLine(FormattableString.Invariant($"{image.Width} {image.Height} 8 [{image.Width} 0 0 {image.Height} 0 0]"));
        _writer.WriteLine("{ currentfile row readhexstring pop } false 3 colorimage");
        WriteImageRows(image, opacity);
        Restore();
    }

    /// <summary>逐行借助 Skia 转为非预乘 RGBA，按原图分辨率输出 RGB，额外内存只与行宽相关。</summary>
    /// <param name="image">原始图片，仍由绘图方持有。</param>
    /// <param name="opacity">图元整体不透明度。</param>
    private void WriteImageRows(SKImage image, byte opacity)
    {
        bool opaque = image.AlphaType == SKAlphaType.Opaque;
        var info = new SKImageInfo(image.Width, 1, SKColorType.Rgba8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul);
        using var row = new SKBitmap(info);
        var pixels = new byte[row.RowBytes];
        var rgb = new byte[checked(image.Width * 3)];
        for (int y = 0; y < image.Height; y++)
        {
            _token.ThrowIfCancellationRequested();
            if (!image.ReadPixels(info, row.GetPixels(), row.RowBytes, 0, y))
                throw new PrintException("无法读取待打印的图片像素。");
            // SkiaSharp 不同版本的 GetPixelSpan 返回类型不同，使用稳定的原生像素地址复用行缓冲。
            System.Runtime.InteropServices.Marshal.Copy(row.GetPixels(), pixels, 0, pixels.Length);
            for (int x = 0; x < image.Width; x++)
            {
                int alpha = opaque ? opacity : (pixels[x * 4 + 3] * opacity + 127) / 255;
                for (int channel = 0; channel < 3; channel++)
                    rgb[x * 3 + channel] = OnWhite(pixels[x * 4 + channel], alpha);
            }
            for (int start = 0; start < rgb.Length; start += 60)
                _writer.WriteLine(Convert.ToHexString(rgb, start, Math.Min(60, rgb.Length - start)));
        }
    }

    /// <summary>复用统一的曲线转换，保留闭合子路径与填充规则。</summary>
    /// <param name="path">待裁剪或填色的轮廓。</param>
    private void WritePath(SKPath path)
    {
        _token.ThrowIfCancellationRequested();
        if (path.FillType is SKPathFillType.InverseEvenOdd or SKPathFillType.InverseWinding)
            throw new PrintException("CUPS 矢量打印不支持反向填充路径。");
        _writer.WriteLine("newpath");
        PrintPath.Visit(path,
            p => _writer.WriteLine($"{Point(p)} moveto"),
            p => _writer.WriteLine($"{Point(p)} lineto"),
            (a, b, c) => _writer.WriteLine($"{Point(a)} {Point(b)} {Point(c)} curveto"),
            () => _writer.WriteLine("closepath"));
    }

    /// <summary>将路径点写为横纵坐标对。</summary>
    /// <param name="point">路径控制点或端点。</param>
    /// <returns>空格分隔的数值。</returns>
    private static string Point(SKPoint point) => $"{Number(point.X)} {Number(point.Y)}";

    /// <summary>将矢量填色通道转为设备 RGB 的单位区间。</summary>
    /// <param name="value">单个颜色通道。</param>
    /// <param name="alpha">不透明度。</param>
    /// <returns>可传给 setrgbcolor 的小数。</returns>
    private static string Channel(byte value, byte alpha) => Number(OnWhite(value, alpha) / 255d);

    /// <summary>Level 2 没有透明合成，按白纸背景预混颜色。</summary>
    /// <param name="value">未预乘的通道值。</param>
    /// <param name="alpha">合并图元透明度后的不透明度。</param>
    /// <returns>输出的八位通道值。</returns>
    private static byte OnWhite(byte value, int alpha) => (byte)(255 - ((255 - value) * alpha + 127) / 255);

    /// <summary>使用固定小数点，避免区域设置或非有限值产生非法指令。</summary>
    /// <param name="value">几何值或颜色值。</param>
    /// <returns>PostScript 数值字面量。</returns>
    private static string Number(double value) => double.IsFinite(value)
        ? value.ToString("0.#####", CultureInfo.InvariantCulture)
        : throw new PrintException("报表打印图元含无效数值。");
}
