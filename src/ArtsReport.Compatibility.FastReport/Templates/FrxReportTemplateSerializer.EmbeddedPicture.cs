using System.Buffers.Binary;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    private const string PngDataPrefix = "data:image/png;base64,";

    /// <summary>将内存字典命中的图片转成规范数据地址，不解析文件位置、网址或任意对象的字符串表示。</summary>
    /// <param name="value">已传入的图片字节、裸 Base64 或带匹配媒体类型的内嵌数据地址。</param>
    /// <returns>实际解码通过的静态位图。无效、超限或媒体类型不符时留空，不向下游转交原值。</returns>
    internal static string ResolveEmbeddedPicture(object value)
    {
        if (OperatingSystem.IsBrowser()) return "";
        try
        {
            byte[] bytes;
            string? header = null;
            switch (value)
            {
                case byte[] data: bytes = data; break;
                case ReadOnlyMemory<byte> memory when memory.Length <= 8 * 1024 * 1024: bytes = memory.ToArray(); break;
                case string text when text.Length <= 12 * 1024 * 1024:
                    int comma = text.IndexOf(',');
                    if (comma >= 0)
                    {
                        if (comma > 32 || !text.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return "";
                        header = text[..(comma + 1)];
                    }
                    bytes = DecodePictureBytes(text, comma + 1);
                    break;
                default: return "";
            }
            // PNG 与模板 Image 属性共享块边界、动画和像素校验，其余格式沿用准备页的静态位图限制。
            if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71]))
                return header is null || header.Equals(PngDataPrefix, StringComparison.OrdinalIgnoreCase)
                    ? PngDataPrefix + NormalizeEmbeddedPng(bytes) : "";
            NativeGraphicsRuntime.EnsureWindowsLibraries();
            string prefix = $"data:{PictureRasterValidator.Validate(bytes)};base64,";
            return header is null || header.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                ? prefix + Convert.ToBase64String(bytes) : "";
        }
        catch (InvalidDataException)
        {
            // 字典中的损坏值仅使当前键留空，不影响本行文字和线条。
            return "";
        }
    }

    /// <summary>仅在 FRX 模板入口解释原生 Image 属性。FPX 继续按准备文件的资源表和独立预算恢复。</summary>
    /// <param name="element">含图片外观和可选内嵌字节的 PictureObject 节点。</param>
    /// <param name="options">接收带原始对象路径和行列号的诊断，控制是否允许有损导入。</param>
    /// <returns>可由设计器和渲染器直接显示的图片，损坏的内嵌内容不回退到外部位置。</returns>
    /// <exception cref="ReportTemplateSerializationException">严格导入遇到无效图片或无法同时保存的来源。</exception>
    private static PictureObject ReadFrxPicture(XElement element, ReportLoadOptions options)
    {
        var picture = MapPicture(element);
        string? image = GetString(element, "Image");
        if (string.IsNullOrEmpty(image))
        {
            // 原生空图片框由打印前事件填图时也沿用默认 Zoom，显式缩放仍由通用映射决定。
            if (picture.Source.Length == 0 && picture.ImageSourceExpression.Length == 0
                && picture.ScriptEvents.Exists(binding => binding.EventName == "BeforePrint")
                && element.Attribute("SizeMode") is null && element.Attribute("Stretch") is null && element.Attribute("ArtsReport.SizeMode") is null)
                picture.SizeMode = PictureSizeMode.Contain;
            return picture;
        }
        if (picture.SourceKind == PictureSourceKind.DataField)
        {
            // 字段与固定图片共用模型的 Source，不能静默以设计期图片替换逐行绑定。
            picture.Source = NormalizeLocalExpression(element, GetString(element, "DataColumn"))!;
            ReportUnsupported(element, options, "FRX_PICTURE_SOURCE_CONFLICT", "图片同时声明了数据字段和内嵌图片，只能保留字段绑定。");
            return picture;
        }

        picture.SourceKind = PictureSourceKind.Base64;
        picture.Source = string.Empty;
        try
        {
            picture.Source = PngDataPrefix + NormalizeEmbeddedPng(DecodePictureBytes(image));
            if (!string.IsNullOrWhiteSpace(GetString(element, "ImageLocation")))
                ReportUnsupported(element, options, "FRX_PICTURE_SOURCE_CONFLICT", "图片同时声明了外部位置和内嵌图片，只能保留内嵌图片。");
            // 原生默认 Zoom。旧版显式 Stretch 和产品扩展继续由通用外观映射处理。
            if (element.Attribute("SizeMode") is null && element.Attribute("Stretch") is null && element.Attribute("ArtsReport.SizeMode") is null)
                picture.SizeMode = PictureSizeMode.Contain;
            // 原生 Zoom 在非正方形框内居中等比缩放。保留模板显式设置的九宫格位置，包括 None。
            if (picture.SizeMode == PictureSizeMode.Contain && element.Attribute("ImageAlign") is null)
                picture.ImageAlign = PictureImageAlign.Center_Center;
        }
        catch (InvalidDataException)
        {
            ReportUnsupported(element, options, "FRX_PICTURE_IMAGE_INVALID",
                "内嵌图片无效或超限。仅支持静态 PNG，单图最多 8 MiB、单边 8192 像素、总计 1600 万像素。");
        }
        return picture;
    }

    /// <summary>依据模型来源写入互斥的 FRX 属性，内嵌图保留原始 PNG 字节，无需访问文件或网址。</summary>
    /// <param name="element">正在构造的图片节点。</param>
    /// <param name="picture">图片模型，内嵌来源接受裸 Base64 或 PNG 数据地址。</param>
    /// <param name="bandDataSourceName">用于恢复字段限定名的带数据源，可为空。</param>
    /// <exception cref="ReportTemplateSerializationException">内嵌来源不满足 PNG 约束时终止保存。</exception>
    private static void WritePictureSource(XElement element, PictureObject picture, string? bandDataSourceName)
    {
        if (picture.SourceKind == PictureSourceKind.DataField)
        {
            AddAttribute(element, "DataColumn", ToFrxDataExpression(picture.Source, bandDataSourceName));
            return;
        }
        string source = picture.Source;
        if (string.IsNullOrEmpty(source)) return;
        if (picture.SourceKind != PictureSourceKind.Base64)
        {
            AddAttribute(element, "ImageLocation", source);
            return;
        }
        try
        {
            // 只有 PNG 改用原生 Image。既有 JPEG、GIF、BMP 继续走 ImageLocation，不改写其编码。
            int comma = source.IndexOf(',');
            byte[] bytes = DecodePictureBytes(source, comma + 1);
            ReadOnlySpan<byte> data = bytes;
            string? legacyMime = data.StartsWith((ReadOnlySpan<byte>)[255, 216, 255]) ? "image/jpeg"
                : data.StartsWith("GIF8"u8) ? "image/gif" : data.StartsWith("BM"u8) ? "image/bmp" : null;
            if (legacyMime is not null && (comma < 0 || source.StartsWith($"data:{legacyMime};base64,", StringComparison.OrdinalIgnoreCase)))
            {
                AddAttribute(element, "ImageLocation", source);
                return;
            }
            if (comma >= 0 && !source.StartsWith(PngDataPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("图片数据地址与 PNG 编码不一致。");
            element.SetAttributeValue("Image", NormalizeEmbeddedPng(bytes));
        }
        catch (InvalidDataException error)
        {
            throw new ReportTemplateSerializationException($"图片“{picture.Name}”无法写入 FRX，内嵌来源须为有效且未超限的静态 PNG。", error);
        }
    }

    /// <summary>读写共用准备图片的单图解码限制，并额外约束含空白的属性总长。</summary>
    /// <param name="image">FRX Image 的裸 Base64 或模型中待保存的图片来源。</param>
    /// <param name="offset">正文起点。FRX 属性从零开始，保存数据地址时跳过媒体声明。</param>
    /// <returns>待检查编码和尺寸的图片字节。</returns>
    /// <exception cref="InvalidDataException">Base64 格式错误或超过单图字节预算。</exception>
    private static byte[] DecodePictureBytes(string image, int offset = 0)
    {
        if (image.Length > 12 * 1024 * 1024) throw new InvalidDataException("内嵌图片编码过长。");
        return FpxPictureResources.DecodeBase64(image[offset..]);
    }

    /// <summary>检查 PNG 结构和像素预算。浏览器不加载原生图形库，其余宿主再完整解码像素。</summary>
    /// <param name="bytes">已限制长度的图片编码字节。</param>
    /// <returns>无空白的规范 Base64，不对 PNG 重新编码。</returns>
    /// <exception cref="InvalidDataException">图片过大、格式错误、缺少必要块或包含动画。</exception>
    private static string NormalizeEmbeddedPng(byte[] bytes)
    {
        ReadOnlySpan<byte> data = bytes;
        if (data.Length is < 57 or > 8 * 1024 * 1024 ||
            !data.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) ||
            BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != 13 || !data[12..16].SequenceEqual("IHDR"u8))
            throw new InvalidDataException("内嵌 PNG 文件头无效或字节超限。");
        int width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        int height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        if (width is < 1 or > 8192 || height is < 1 or > 8192 || (long)width * height > 16_000_000)
            throw new InvalidDataException("内嵌 PNG 像素超限。");

        // 按块边界识别动画控制块，避免压缩数据中的同名字节造成误判。
        bool hasPixels = false;
        data = data[33..];
        while (data.Length >= 12)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data);
            var type = data[4..8];
            if (length < 0 || length > data.Length - 12 || type.SequenceEqual("acTL"u8))
                throw new InvalidDataException("内嵌 PNG 块长度无效或包含动画。");
            if (type.SequenceEqual("IEND"u8)) break;
            if (length > 0 && type.SequenceEqual("IDAT"u8)) hasPixels = true;
            data = data[(length + 12)..];
        }
        if (!hasPixels || data.Length != 12 || !data.SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130]))
            throw new InvalidDataException("内嵌 PNG 缺少像素数据或结束块。");
        if (!OperatingSystem.IsBrowser())
        {
            NativeGraphicsRuntime.EnsureWindowsLibraries();
            PictureRasterValidator.Validate(bytes);
        }
        return Convert.ToBase64String(bytes);
    }
}
