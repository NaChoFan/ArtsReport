using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport.Prepared;

/// <summary>在物理页下冻结已求值水印，图片与正文共用位图验证、资源索引和总量限制。</summary>
internal static class FpxWatermarkSnapshot
{
    internal const string Element = "ArtsReport.Watermark";
    private static readonly HashSet<string> Attributes = new(StringComparer.Ordinal)
    {
        "Text", "FontFamily", "FontSize", "TextColor", "TextRotation", "ShowTextOnTop",
        "ImageIndex", "ImageSize", "ImageTransparency", "ShowImageOnTop",
    };

    /// <summary>写出页面级水印，多个页面使用同一 PNG 时只保存一组资源字节。</summary>
    /// <param name="watermark">布局引擎生成的单页快照，不再执行文字表达式。</param>
    /// <param name="resources">随当前文档销毁的嵌入资源表。</param>
    /// <param name="budget">包含取消检查的输出预算。</param>
    /// <returns>插入当前 ReportPage 的独立水印节点。</returns>
    /// <exception cref="InvalidDataException">位图验证失败、数值非法或超出预算。</exception>
    internal static XElement Write(LayoutWatermark watermark, FpxPictureWriteResources resources, FpxReadBudget budget)
    {
        var item = new XElement(Element, new XAttribute("Text", watermark.Text), new XAttribute("FontFamily", watermark.FontFamily),
            FpxPreparedLayoutWriter.A("FontSize", watermark.FontSize), new XAttribute("TextColor", watermark.TextColor),
            new XAttribute("TextRotation", watermark.TextRotation), new XAttribute("ShowTextOnTop", watermark.ShowTextOnTop),
            new XAttribute("ImageSize", watermark.ImageSize), FpxPreparedLayoutWriter.A("ImageTransparency", watermark.ImageTransparency),
            new XAttribute("ShowImageOnTop", watermark.ShowImageOnTop));
        if (!string.IsNullOrEmpty(watermark.ImageBase64))
            item.SetAttributeValue("ImageIndex", resources.Add("data:image/png;base64," + watermark.ImageBase64));
        FpxPreparedLayoutWriter.Count(item, 4, budget);
        return item;
    }

    /// <summary>拒绝不明属性、外部图片和无法安全用于样式的字体或色值，只消费已经冻结的值。</summary>
    /// <param name="node">当前页唯一的自有水印节点。</param>
    /// <param name="resources">共享图片读取及已校验资源缓存。</param>
    /// <returns>按原坐标层次绘制的文字及可选静态图片水印。</returns>
    /// <exception cref="InvalidDataException">存在不支持的子对象、外观、标量或损坏的图片引用。</exception>
    internal static LayoutWatermark Read(FpxPreparedXmlNode node, FpxPictureResources resources)
    {
        FpxValues.Attributes(node, Attributes);
        if (node.SourcePrototype is not null || node.Children.Count != 0)
            throw FpxDiagnostics.At("FPX产品水印不能包含源对象或子节点", node);
        var value = new LayoutWatermark();
        string family = FpxValues.Text(node, "FontFamily") ?? value.FontFamily;
        string color = FpxValues.Text(node, "TextColor") ?? value.TextColor;
        double size = FpxValues.Number(node, "FontSize", value.FontSize, true);
        double transparency = FpxValues.Number(node, "ImageTransparency", 0, true);
        if (string.IsNullOrWhiteSpace(family) || family.Any(c => char.IsControl(c) || c is '\\' or '\'' or '"') ||
            color.Length is not (7 or 9) || color[0] != '#' || color.Skip(1).Any(c => !Uri.IsHexDigit(c)) ||
            size is <= 0 or > 10000 || transparency > 1)
            throw FpxDiagnostics.At("FPX产品水印字体、颜色、字号或透明度无效", node);

        FpxValues.Choice(node, "TextRotation", Enum.GetNames<WatermarkTextRotation>());
        FpxValues.Choice(node, "ImageSize", Enum.GetNames<WatermarkImageSize>());
        value.Text = FpxValues.Text(node, "Text") ?? string.Empty;
        value.FontFamily = family;
        value.FontSize = size;
        value.TextColor = color;
        if (FpxValues.Text(node, "TextRotation") is string rotation) value.TextRotation = Enum.Parse<WatermarkTextRotation>(rotation, true);
        value.ShowTextOnTop = FpxValues.Boolean(node, "ShowTextOnTop", value.ShowTextOnTop);
        if (FpxValues.Text(node, "ImageIndex") is not null) value.ImageBase64 = resources.ResolveWatermark(node);
        if (FpxValues.Text(node, "ImageSize") is string mode) value.ImageSize = Enum.Parse<WatermarkImageSize>(mode, true);
        value.ImageTransparency = transparency;
        value.ShowImageOnTop = FpxValues.Boolean(node, "ShowImageOnTop", value.ShowImageOnTop);
        return value;
    }
}
