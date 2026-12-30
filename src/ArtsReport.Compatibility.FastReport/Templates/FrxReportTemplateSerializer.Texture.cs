using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>从指定画刷槽读取纹理。原生位图和图片对象共用字节上限及 PNG 结构验证。</summary>
    /// <param name="element">原生带、图形或文字对象。</param>
    /// <param name="slot">背景 Fill 或文字 TextFill。</param>
    /// <returns>可单独修改的纹理，其他画刷返回空。</returns>
    private static ReportTextureFill? ReadTexture(XElement element, string slot)
    {
        if (GetString(element, slot) != "Texture") return null;
        string prefix = slot + ".";
        try
        {
            byte[] bytes = DecodePictureBytes(GetString(element, prefix + "ImageData") ?? "");
            ReportTextureFill texture = new()
            {
                ImageData = bytes is [137, ..] ? NormalizeEmbeddedPng(bytes) : Convert.ToBase64String(bytes),
                ImageWidth = GetNullableInt(element, prefix + "ImageWidth") ?? 0,
                ImageHeight = GetNullableInt(element, prefix + "ImageHeight") ?? 0,
                ImageOffsetX = GetNullableInt(element, prefix + "ImageOffsetX") ?? 0,
                ImageOffsetY = GetNullableInt(element, prefix + "ImageOffsetY") ?? 0,
                PreserveAspectRatio = GetBool(element, prefix + "PreserveAspectRatio", true),
                WrapMode = Enum.TryParse(GetString(element, prefix + "WrapMode") ?? "Tile", true, out TextureWrapMode mode)
                    ? mode : throw new InvalidDataException("未知纹理平铺方式。")
            };
            texture.ResolveBitmap();
            return texture;
        }
        catch (InvalidDataException error)
        {
            throw new ReportTemplateSerializationException($"{element.Attribute("Name")?.Value} 的 {slot} 纹理无效：{error.Message}", error);
        }
    }

    /// <summary>以原生属性写回纹理，不写入 URL 或浏览器专用样式。</summary>
    /// <param name="element">待输出的对象。</param>
    /// <param name="slot">画刷属性名。</param>
    /// <param name="texture">为空时保持对象原有颜色。</param>
    private static void WriteTexture(XElement element, string slot, ReportTextureFill? texture)
    {
        if (texture is null) return;
        texture.ResolveBitmap();
        element.SetAttributeValue(slot, "Texture");
        element.SetAttributeValue(slot + ".Color", null);
        element.SetAttributeValue(slot + ".ImageWidth", texture.ImageWidth);
        element.SetAttributeValue(slot + ".ImageHeight", texture.ImageHeight);
        element.SetAttributeValue(slot + ".ImageOffsetX", texture.ImageOffsetX);
        element.SetAttributeValue(slot + ".ImageOffsetY", texture.ImageOffsetY);
        element.SetAttributeValue(slot + ".PreserveAspectRatio", texture.PreserveAspectRatio);
        element.SetAttributeValue(slot + ".WrapMode", texture.WrapMode);
        element.SetAttributeValue(slot + ".ImageData", texture.ImageData);
    }
}
