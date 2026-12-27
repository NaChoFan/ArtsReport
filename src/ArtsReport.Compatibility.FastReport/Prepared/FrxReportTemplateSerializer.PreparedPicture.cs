using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    private static readonly string[] PreparedPictureAttributes = ["Image", "ImageIndex", "ImageFormat", "ImageLocation", "ImageSourceExpression", "SizeMode", "ArtsReport.SizeMode", "ArtsReport.PictureSourceKind",
        "ImageAlign", "Shape", "MaxWidth", "MaxHeight", "ShowErrorImage", "Angle", "Grayscale", "Transparency", "Tile", "Padding", "TransparentColor", "Stretch", "KeepAspectRatio"];

    internal static LayoutComponent RestorePreparedPicture(FpxPreparedXmlNode node, double left, double top, FpxPictureResources resources)
    {
        FpxValues.Attributes(node, PrimitiveCommon.Value, PreparedPictureAttributes.ToHashSet(StringComparer.Ordinal));
        if (node.Children.Count != 0 || node.SourcePrototype?.HasElements == true) throw FpxDiagnostics.At("FPX图片复杂属性尚未恢复", node);
        FpxValues.Choice(node, "Border.Style", "Solid");
        FpxValues.Choice(node, "ImageFormat", "Png", "Jpeg", "Gif", "Bmp");
        FpxValues.Choice(node, "SizeMode", "Normal", "StretchImage", "Stretch", "Zoom", "AutoSize");
        FpxValues.Choice(node, "ArtsReport.SizeMode", Enum.GetNames<PictureSizeMode>());
        FpxValues.Choice(node, "ArtsReport.PictureSourceKind", Enum.GetNames<PictureSourceKind>());
        FpxValues.Choice(node, "ImageAlign", Enum.GetNames<PictureImageAlign>()); FpxValues.Choice(node, "Shape", Enum.GetNames<PictureShape>());
        foreach (string name in new[] { "Grayscale", "Tile", "ShowErrorImage", "Stretch", "KeepAspectRatio" }) _ = FpxValues.Boolean(node, name, false);
        double transparency = FpxValues.Number(node, "Transparency", 0, true), angle = FpxValues.Number(node, "Angle", 0);
        if (transparency > 1 || angle != Math.Truncate(angle) || angle is < 0 or > 359) throw FpxDiagnostics.At("FPX图片角度/透明度超出可恢复范围", node);
        // 尺寸在准备时已确定；不让MapPicture的MaxWidth/Height设置器再次收缩最终组件。
        XElement element = new("PictureObject", node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        // 原生构造器默认Zoom，不沿用旧FRX模板Stretch缺省迁移规则；AutoSize的最终尺寸已冻结，绘制等同Normal。
        if (FpxValues.Text(node, "SizeMode") is null && FpxValues.Text(node, "Stretch") is null) element.SetAttributeValue("SizeMode", "Zoom");
        if (string.Equals(FpxValues.Text(node, "SizeMode"), "AutoSize", StringComparison.OrdinalIgnoreCase)) element.SetAttributeValue("SizeMode", "Normal");
        foreach (string name in new[] { "MaxWidth", "MaxHeight" }) { _ = FpxValues.Number(node, name, 0, true); element.Attribute(name)?.Remove(); }
        element.SetAttributeValue("Width", FpxValues.Text(node, "Width") ?? "0"); element.SetAttributeValue("Height", FpxValues.Text(node, "Height") ?? "0");
        PictureObject picture = MapPicture(element);
        try { picture.Padding = ToPicturePadding(ParseNativePadding(FpxValues.Text(node, "Padding") ?? "0,0,0,0", "PictureObject.Padding")); }
        catch (ArtsReport.Serialization.ReportTemplateSerializationException error) { throw FpxDiagnostics.At("FPX图片留白无效", node, error); }
        if (picture.Padding.Left > picture.Width / 2 || picture.Padding.Right > picture.Width / 2 || picture.Padding.Top > picture.Height / 2 || picture.Padding.Bottom > picture.Height / 2)
            throw FpxDiagnostics.At("FPX图片留白超出当前布局可恢复范围", node);
        picture.SourceKind = FpxValues.Text(node, "ArtsReport.PictureSourceKind") is string kind ? Enum.Parse<PictureSourceKind>(kind, true) : PictureSourceKind.Base64;
        string? transparentColor = FpxValues.Text(node, "TransparentColor");
        picture.TransparentColor = transparentColor is null || transparentColor.Equals("Transparent", StringComparison.OrdinalIgnoreCase) ? null : PreparedColor(node, "TransparentColor", null);
        LayoutComponent result = CreatePreparedAppearance(node, picture, left, top);
        PictureLayoutContent content = ReportPrimitiveContentFactory.CreatePicture(picture, resources.Resolve(node));
        // 已准备字节是显示依据；原生格式声明保留为快照元数据，不在这里执行图片setter的重新转码行为。
        content.NativeImageFormat = FpxValues.Text(node, "ImageFormat");
        result.Content = content; FpxSnapshotMetadata.RestoreComponent(node, result);
        return result;
    }

    private static PicturePadding ToPicturePadding(ReportPadding value) => new() { Left = value.Left, Top = value.Top, Right = value.Right, Bottom = value.Bottom };

    private static XElement CreatePreparedPictureElement(LayoutComponent component, LayoutRectangle band, FpxPictureWriteResources resources)
    {
        if (component.Content is not PictureLayoutContent picture) throw new InvalidDataException("准备图片缺少对应布局内容。");
        int imageIndex = resources.Add(picture.Source);
        XElement element = new("PictureObject", new XAttribute("ImageIndex", imageIndex), new XAttribute("SizeMode", picture.SizeMode switch
        { PictureSizeMode.Normal => "Normal", PictureSizeMode.Stretch => "StretchImage", _ => "Zoom" }),
            new XAttribute("ArtsReport.SizeMode", picture.SizeMode), new XAttribute("ArtsReport.PictureSourceKind", picture.SourceKind),
            new XAttribute("ImageAlign", picture.ImageAlign), new XAttribute("Shape", picture.Shape), new XAttribute("ShowErrorImage", picture.ShowErrorImage),
            new XAttribute("Angle", picture.Angle), new XAttribute("Grayscale", picture.Grayscale), new XAttribute("Tile", picture.Tile),
            FpxPreparedLayoutWriter.A("Transparency", picture.Transparency), new XAttribute("Padding", string.Join(",", new[]
                { picture.PaddingLeft, picture.PaddingTop, picture.PaddingRight, picture.PaddingBottom }.Select(value => FpxPreparedLayoutWriter.A("Padding", value * 3.78).Value))),
            new XAttribute("Fill", component.Background ?? "Transparent"), new XAttribute("Border.Color", component.BorderColor), FpxPreparedLayoutWriter.A("Border.Width", component.BorderWidth));
        if (picture.TransparentColor is not null) element.SetAttributeValue("TransparentColor", picture.TransparentColor);
        if (picture.NativeImageFormat is not null) element.SetAttributeValue("ImageFormat", picture.NativeImageFormat);
        WritePreparedFrame(element, component, band); FpxSnapshotMetadata.WriteComponent(element, component); return element;
    }
}
