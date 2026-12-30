using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>将静态 SVG 作为可编辑的内嵌图片读入，保留旋转、灰度和边框，禁止回退到外部来源。</summary>
    /// <param name="element">包含 SvgData 的 SVGObject。</param>
    /// <param name="options">严格模式拒绝无效图形，审阅模式只保留空框及带位置的诊断。</param>
    /// <returns>可走统一画布、预览和打印链路的图片。</returns>
    private static PictureObject ReadEmbeddedSvg(XElement element, ReportLoadOptions options)
    {
        var picture = MapPicture(element);
        picture.SourceKind = PictureSourceKind.Base64;
        picture.Source = string.Empty;
        picture.ImageSourceExpression = string.Empty;
        if (element.Attribute("ImageLocation") != null || element.Attribute("Image") != null ||
            element.Attribute("DataColumn") != null || element.Attribute("ImageSourceExpression") != null)
            ReportUnsupported(element, options, "FRX_PICTURE_SOURCE_CONFLICT", "静态 SVG 图片不能同时绑定其他来源。");
        try
        {
            picture.Source = EmbeddedSvgImage.Prefix + EmbeddedSvgImage.Normalize((string?)element.Attribute("SvgData") ?? "");
        }
        catch (InvalidDataException)
        {
            ReportUnsupported(element, options, "FRX_SVG_UNSUPPORTED",
                "仅支持带 viewBox 的静态 SVG 路径、分组、矩阵变换与纯色。拒绝脚本、外部引用、无效或超限的内容。");
        }
        if (element.Attribute("SizeMode") is null && element.Attribute("Stretch") is null && element.Attribute("ArtsReport.SizeMode") is null)
            picture.SizeMode = PictureSizeMode.Contain;
        if (picture.SizeMode == PictureSizeMode.Contain && element.Attribute("ImageAlign") is null)
            picture.ImageAlign = PictureImageAlign.Center_Center;
        return picture;
    }

    /// <summary>将仍使用内嵌 SVG 的图片写回原生节点。用户更换图片后按新来源保存，不复用旧图。</summary>
    /// <param name="element">已具备通用图片外观的输出节点。</param>
    /// <param name="picture">需要持久化的图片。</param>
    /// <returns>原生 SVG 已写入时为真，其他图片继续使用原有保存流程。</returns>
    /// <exception cref="ReportTemplateSerializationException">图形内容无法安全写入或同时绑定表达式。</exception>
    private static bool TryWriteEmbeddedSvg(XElement element, PictureObject picture)
    {
        if (picture.SourceKind != PictureSourceKind.Base64 || string.IsNullOrEmpty(picture.Source) ||
            !picture.Source.StartsWith(EmbeddedSvgImage.Prefix, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(picture.ImageSourceExpression))
            throw new ReportTemplateSerializationException($"图片“{picture.Name}”不能同时使用静态 SVG 和图片表达式。");
        try
        {
            element.Name = "SVGObject";
            element.SetAttributeValue("SvgData", EmbeddedSvgImage.Normalize(picture.Source[EmbeddedSvgImage.Prefix.Length..]));
            return true;
        }
        catch (InvalidDataException error)
        {
            throw new ReportTemplateSerializationException($"图片“{picture.Name}”包含无效或不支持的 SVG 图元。", error);
        }
    }
}
