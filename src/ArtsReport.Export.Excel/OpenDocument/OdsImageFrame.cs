using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>保存原生图片资源、可见物理框和效果；完整组件占用区域由统一绘图计划保存。</summary>
/// <param name="Resource">整本工作簿共享的静态位图。</param>
/// <param name="Bounds">实际输出的毫米图片框。</param>
internal sealed record OdsImageFrame(OdsImageResource Resource, LayoutRectangle Bounds)
{
    /// <summary>获取逐轴相对原图毫米的原生裁剪；null表示整图可见。</summary>
    internal OdsImageClip? Clip { get; init; }

    /// <summary>获取是否通过原生颜色模式显示灰度；不修改原图RGB/alpha字节。</summary>
    internal bool Grayscale { get; init; }

    /// <summary>获取原图整体透明度，有限0..1，0不透明、1全透明；独立于每像素alpha。</summary>
    internal double Transparency { get; init; }

    /// <summary>计划矩形位图及可表达的原生裁剪；尚未实现的效果明确拒绝，既不改源字节也不栅格化整页。</summary>
    /// <param name="component">已准备组件的装饰信息；当前不支持的装饰必须拒绝。</param>
    /// <param name="bounds">包含容器偏移的非负有限毫米范围。</param>
    /// <param name="picture">已解析的来源、缩放、九宫格和毫米内边距。</param>
    /// <param name="images">本次工作簿共享的嵌入资源目录。</param>
    /// <returns>可见图片框及独立原图裁剪量，不修改准备对象。</returns>
    /// <exception cref="ReportRenderingException">几何或效果无效，或裁剪无法可靠表达。</exception>
    internal static OdsImageFrame Create(LayoutComponent component, LayoutRectangle bounds, PictureLayoutContent picture, OdsImageCatalog images)
    {
        double[] lengths = [bounds.Left, bounds.Top, bounds.Width, bounds.Height, picture.PaddingLeft, picture.PaddingTop, picture.PaddingRight, picture.PaddingBottom];
        if (lengths.Any(value => !double.IsFinite(value) || value < 0) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom))
            throw new ReportRenderingException("ODS图片坐标、尺寸与内边距必须是非负有限毫米值。");
        double width = bounds.Width - picture.PaddingLeft - picture.PaddingRight, height = bounds.Height - picture.PaddingTop - picture.PaddingBottom;
        if (width <= 0 || height <= 0) throw new ReportRenderingException("ODS图片内容区域必须具有正宽高。");
        if (!Enum.IsDefined(picture.SizeMode) || !Enum.IsDefined(picture.ImageAlign)) throw new ReportRenderingException("ODS图片缩放或对齐枚举值无效。");
        if (!double.IsFinite(picture.Transparency) || picture.Transparency is < 0 or > 1)
            throw new ReportRenderingException("ODS图片透明度必须是0到1之间的有限值。");
        if (picture.Shape != PictureShape.Rectangle || picture.Angle != 0
            || picture.Tile || !string.IsNullOrWhiteSpace(picture.TransparentColor)
            || component.Background is not null || component.BorderLines != ReportBorderLines.None)
            throw new ReportRenderingException("ODS图片当前阶段尚不支持形状、旋转、平铺、色键或组件背景/边框，不能静默丢弃。");
        OdsImageResource resource = images.Resolve(picture.Source);
        double imageWidth = width, imageHeight = height;
        if (picture.SizeMode is PictureSizeMode.Contain or PictureSizeMode.Cover)
        {
            double scale = picture.SizeMode == PictureSizeMode.Cover ? Math.Max(width / resource.PixelWidth, height / resource.PixelHeight)
                : Math.Min(width / resource.PixelWidth, height / resource.PixelHeight);
            imageWidth = resource.PixelWidth * scale; imageHeight = resource.PixelHeight * scale;
        }
        else if (picture.SizeMode == PictureSizeMode.Normal)
        {
            imageWidth = LayoutUnitConverter.PixelsToMillimeters(resource.PixelWidth); imageHeight = LayoutUnitConverter.PixelsToMillimeters(resource.PixelHeight);
        }
        double x = bounds.Left + picture.PaddingLeft, y = bounds.Top + picture.PaddingTop;
        if (picture.ImageAlign is PictureImageAlign.Top_Right or PictureImageAlign.Center_Right or PictureImageAlign.Bottom_Right) x += width - imageWidth;
        else if (picture.ImageAlign is PictureImageAlign.Top_Center or PictureImageAlign.Center_Center or PictureImageAlign.Bottom_Center) x += (width - imageWidth) / 2;
        if (picture.ImageAlign is PictureImageAlign.Bottom_Left or PictureImageAlign.Bottom_Center or PictureImageAlign.Bottom_Right) y += height - imageHeight;
        else if (picture.ImageAlign is PictureImageAlign.Center_Left or PictureImageAlign.Center_Center or PictureImageAlign.Center_Right) y += (height - imageHeight) / 2;
        LayoutRectangle full = new(x, y, imageWidth, imageHeight);
        // 与写出毫米精度一致地识别裁剪轴，避免Contain的浮点尾差触发虚假的密度依赖。
        bool cropX = Math.Round(imageWidth - width, 6) > 0, cropY = Math.Round(imageHeight - height, 6) > 0;
        double left = cropX ? Math.Max(x, bounds.Left + picture.PaddingLeft) : x;
        double top = cropY ? Math.Max(y, bounds.Top + picture.PaddingTop) : y;
        double right = Math.Min(full.Right, bounds.Right - picture.PaddingRight), bottom = Math.Min(full.Bottom, bounds.Bottom - picture.PaddingBottom);
        LayoutRectangle frame = new(left, top, cropX ? right - left : imageWidth, cropY ? bottom - top : imageHeight);
        if (frame.Width < .000001 || frame.Height < .000001 || !double.IsFinite(full.Right) || !double.IsFinite(full.Bottom)
            || !double.IsFinite(frame.Right) || !double.IsFinite(frame.Bottom))
            throw new ReportRenderingException("ODS图片框超出有限长度或小于当前毫米精度。");
        return new(resource, frame) { Clip = OdsImageClip.Create(resource, full, frame), Grayscale = picture.Grayscale, Transparency = picture.Transparency };
    }

}
