using System.Buffers.Binary;

namespace ArtsReport.Core;

/// <summary>可编辑的位图纹理。尺寸和偏移为原生 96 DPI 设计像素，只接受内嵌位图。</summary>
public sealed class ReportTextureFill
{
    /// <summary>获取或设置 PNG、JPEG 或图标的纯 Base64 数据，不接受地址。</summary>
    public string ImageData { get; set; } = "";
    /// <summary>获取或设置单块图像的像素宽度，零表示使用原图宽度。</summary>
    public int ImageWidth { get; set; }
    /// <summary>获取或设置单块图像的像素高度，零表示使用原图高度。</summary>
    public int ImageHeight { get; set; }
    /// <summary>获取或设置只指定一个尺寸时是否按位图比例求另一尺寸。</summary>
    public bool PreserveAspectRatio { get; set; } = true;
    /// <summary>获取或设置位图平铺、边界裁切和镜像方式。</summary>
    public TextureWrapMode WrapMode { get; set; }
    /// <summary>获取或设置相对于对象左边缘的横向像素偏移，可为负数。</summary>
    public int ImageOffsetX { get; set; }
    /// <summary>获取或设置相对于对象上边缘的纵向像素偏移，可为负数。</summary>
    public int ImageOffsetY { get; set; }

    /// <summary>校验内嵌图像类型、尺寸及字节预算，返回仅含规范 Base64 的安全地址和设计像素尺寸。</summary>
    /// <returns>可用作内嵌图片的地址和单块宽高。拒绝路径、外部地址、SVG 和其他活动内容。</returns>
    /// <exception cref="InvalidDataException">纹理格式错误、声明尺寸或源位图超出预算。</exception>
    public (string Source, int Width, int Height) ResolveBitmap()
    {
        if (ImageData is null || ImageData.Length > 12 * 1024 * 1024 || !Enum.IsDefined(WrapMode))
            throw new InvalidDataException("纹理编码过长或平铺方式无效。");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(ImageData); }
        catch (FormatException error) { throw new InvalidDataException("纹理必须为内嵌位图的 Base64。", error); }
        ReadOnlySpan<byte> data = bytes;
        if (data.Length is < 24 or > 8 * 1024 * 1024) throw new InvalidDataException("纹理字节数量无效。");
        (string type, int width, int height) = ReadHeader(data);
        if (width is < 1 or > 8192 || height is < 1 or > 8192 || (long)width * height > 16_000_000 ||
            ImageWidth is < 0 or > 8192 || ImageHeight is < 0 or > 8192)
            throw new InvalidDataException("纹理尺寸超限。");
        int w = ImageWidth > 0 ? ImageWidth : PreserveAspectRatio && ImageHeight > 0 ? Math.Max(1, width * ImageHeight / height) : width;
        int h = ImageHeight > 0 ? ImageHeight : PreserveAspectRatio && ImageWidth > 0 ? Math.Max(1, height * ImageWidth / width) : height;
        if (w > 8192 || h > 8192 || (long)w * h > 16_000_000) throw new InvalidDataException("纹理平铺面积超限。");
        return ($"data:image/{type};base64,{Convert.ToBase64String(bytes)}", w, h);
    }

    /// <summary>只解析位图容器的尺寸，不在布局线程解码像素。JPEG 的帧头按段长跳过元数据。</summary>
    /// <param name="data">已限制长度的内嵌位图字节。</param>
    /// <returns>封闭集合中的 MIME 子类型和源像素宽高。</returns>
    private static (string Type, int Width, int Height) ReadHeader(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[137,80,78,71,13,10,26,10]) && data[12..16].SequenceEqual("IHDR"u8))
            return ("png", BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
        if (data.StartsWith((ReadOnlySpan<byte>)[0,0,1,0]) && BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) is > 0 and <= 256)
            return ("x-icon", data[6] == 0 ? 256 : data[6], data[7] == 0 ? 256 : data[7]);
        if (data.StartsWith((ReadOnlySpan<byte>)[255,216]))
        {
            data = data[2..];
            while (data.Length >= 9 && data[0] == 255)
            {
                int length = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
                if (length < 2 || length > data.Length - 2) break;
                if (data[1] is 192 or 193 or 194 && length >= 7)
                    return ("jpeg", BinaryPrimitives.ReadUInt16BigEndian(data[7..]), BinaryPrimitives.ReadUInt16BigEndian(data[5..]));
                data = data[(length + 2)..];
            }
        }
        throw new InvalidDataException("纹理仅支持内嵌 PNG、JPEG 或 ICO 位图。");
    }
}
