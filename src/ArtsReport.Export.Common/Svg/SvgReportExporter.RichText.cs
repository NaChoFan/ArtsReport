using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Common;

public sealed partial class SvgReportExporter
{
    /// <summary>本机SVG复用富文本绘制，文字转为轮廓而非位图；快照行距、字符底色和下划线不另写布局算法。</summary>
    private static void AppendRtfVector(StringBuilder builder, LayoutComponent component, string resourcePrefix)
    {
        if (OperatingSystem.IsBrowser()) throw new ReportRenderingException("浏览器宿主暂不支持RTF字形轮廓SVG，请通过Server或桌面宿主导出SVG。");
        double x = Px(component.Bounds.Left), y = Px(component.Bounds.Top), width = Px(component.Bounds.Width), height = Px(component.Bounds.Height);
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height)
            || width > float.MaxValue || height > float.MaxValue)
            throw new ReportRenderingException("SVG富文本矩形必须为可绘制的有限范围。");
        if (width <= 0 || height <= 0) return;
        var content = (RichTextLayoutContent)component.Content!;
        using var block = SkiaRichTextBlock.Create(content, component, new() { UnitsPerPoint = 96f / 72, MaximumWidth = (float)width,
            PicturesInParagraph = content.PicturesInParagraph });
        using MemoryStream stream = new();
        // SKSvgCanvas释放时才补齐XML尾部；先结束画布，再读取流，不把半成品写到外层SVG。
        using (var canvas = SKSvgCanvas.Create(SKRect.Create((float)width, (float)height), stream))
        {
            canvas.ClipRect(SKRect.Create((float)width, (float)height));
            block.Draw(canvas, 0, 0, textAsPaths: true); canvas.Flush();
        }
        XElement root = XElement.Parse(Encoding.UTF8.GetString(stream.ToArray()));
        PrefixResourceIds(root, resourcePrefix);
        root.SetAttributeValue("class", "rtf-vector");
        root.SetAttributeValue("x", N(x)); root.SetAttributeValue("y", N(y));
        root.SetAttributeValue("width", N(width)); root.SetAttributeValue("height", N(height));
        root.SetAttributeValue("viewBox", $"0 0 {N(width)} {N(height)}"); root.SetAttributeValue("overflow", "hidden");
        root.AddFirst(new XElement(root.Name.Namespace + "title", RichTextPlainTextConverter.ToPlainText(content)));
        builder.Append(root.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>原生片段各自生成的clip/资源编号需要加本次对象前缀，跨对象跨页不能错误引用另一块裁剪。</summary>
    private static void PrefixResourceIds(XElement root, string prefix)
    {
        var ids = root.DescendantsAndSelf().Attributes("id").ToDictionary(attribute => attribute.Value, attribute => $"{prefix}-{attribute.Value}", StringComparer.Ordinal);
        foreach (var attribute in root.DescendantsAndSelf().Attributes())
        {
            if (attribute.Name.LocalName == "id") attribute.Value = ids[attribute.Value];
            else if (attribute.Name.LocalName == "href" && attribute.Value.StartsWith('#') && ids.TryGetValue(attribute.Value[1..], out string? target))
                attribute.Value = $"#{target}";
            else attribute.Value = SvgResourceUrlRegex().Replace(attribute.Value, match => ids.TryGetValue(match.Groups[1].Value, out string? id) ? $"url(#{id})" : match.Value);
        }
    }

    [GeneratedRegex("url\\(\\s*['\"]?#([^)'\"\\s]+)['\"]?\\s*\\)")]
    private static partial Regex SvgResourceUrlRegex();
}
