using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using static ArtsReport.Export.Common.Presentation.PresentationPackage;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>生成 ODF 1.3 演示文稿，按物理尺寸复用母版并保留可编辑绘图和文本。</summary>
internal sealed class OdpWriter(PresentationPackage package)
{
    /// <summary>ODP 的标准媒体类型及首个无压缩条目内容。</summary>
    internal const string Mime = "application/vnd.oasis.opendocument.presentation";
    private const string Urn = "urn:oasis:names:tc:opendocument:xmlns:";
    private static readonly XNamespace Office = Urn + "office:1.0";
    private static readonly XNamespace Draw = Urn + "drawing:1.0";
    private static readonly XNamespace Text = Urn + "text:1.0";
    private static readonly XNamespace Style = Urn + "style:1.0";
    private static readonly XNamespace Fo = Urn + "xsl-fo-compatible:1.0";
    private static readonly XNamespace Svg = Urn + "svg-compatible:1.0";
    private static readonly XNamespace Manifest = Urn + "manifest:1.0";
    private static readonly XNamespace Meta = Urn + "meta:1.0";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Link = "http://www.w3.org/1999/xlink";
    private readonly XElement _styles = new(Office + "automatic-styles");
    private readonly Dictionary<string, string> _styleNames = new(StringComparer.Ordinal);

    /// <summary>写入包首项、全部页面、自动样式、母版、元数据和媒体清单。</summary>
    /// <param name="context">报表元数据。</param>
    /// <param name="pages">经过用途过滤的物理页面。</param>
    internal void Write(RenderContext context, IReadOnlyList<ReportLayoutPage> pages)
    {
        package.Store("mimetype", Encoding.ASCII.GetBytes(Mime));
        var presentation = new XElement(Office + "presentation");
        var layouts = new XElement(Office + "automatic-styles");
        var masters = new XElement(Office + "master-styles");
        Dictionary<(double Width, double Height), int> sizes = [];
        for (int index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            if (!sizes.TryGetValue((page.Width, page.Height), out int id))
            {
                id = sizes.Count + 1;
                sizes.Add((page.Width, page.Height), id);
                layouts.Add(new XElement(Style + "page-layout", new XAttribute(Style + "name", $"Layout{id}"),
                    new XElement(Style + "page-layout-properties", new XAttribute(Fo + "page-width", Mm(page.Width)),
                        new XAttribute(Fo + "page-height", Mm(page.Height)), new XAttribute(Fo + "margin", "0mm"),
                        new XAttribute(Style + "print-orientation", page.Width > page.Height ? "landscape" : "portrait"))));
                masters.Add(new XElement(Style + "master-page", new XAttribute(Style + "name", $"Master{id}"),
                    new XAttribute(Style + "page-layout-name", $"Layout{id}")));
            }
            var slide = new XElement(Draw + "page", new XAttribute(Draw + "name", $"Slide{index + 1}"),
                new XAttribute(Draw + "master-page-name", $"Master{id}"));
            int order = 0;
            foreach (var item in new SlideBuilder(package).Build(page))
            {
                package.Token.ThrowIfCancellationRequested();
                slide.Add(Drawing(item, order++));
            }
            presentation.Add(slide);
        }
        package.Xml("content.xml", Root("document-content", _styles, new XElement(Office + "body", presentation)));
        var dash = new XElement(Draw + "stroke-dash", new XAttribute(Draw + "name", "Dashed"), new XAttribute(Draw + "style", "rect"),
            new XAttribute(Draw + "dots1", 1), new XAttribute(Draw + "dots1-length", "300%"), new XAttribute(Draw + "distance", "100%"));
        package.Xml("styles.xml", Root("document-styles", new XElement(Office + "styles", dash), layouts, masters));
        package.Xml("meta.xml", Root("document-meta", new XElement(Office + "meta", new XElement(Dc + "title", Clean(context.Title)),
            new XElement(Dc + "creator", Clean(context.Author)), new XElement(Dc + "subject", Clean(context.Subject)),
            new XElement(Meta + "keyword", Clean(context.Keywords)))));
        package.Xml("META-INF/manifest.xml", new(Manifest + "manifest", new XAttribute(XNamespace.Xmlns + "manifest", Manifest),
            new XAttribute(Manifest + "version", "1.3"), Entry("/", Mime), Entry("content.xml", "text/xml"),
            Entry("styles.xml", "text/xml"), Entry("meta.xml", "text/xml"), package.Images.Select(i => Entry(i.Key, i.Value))));
    }

    /// <summary>生成一项图形，线段使用独立端点，其他对象使用位置和大小。</summary>
    /// <param name="item">绘制对象。</param>
    /// <param name="order">当前页内的层级。</param>
    /// <returns>可直接插入页面的绘图元素。</returns>
    private XElement Drawing(SlideDrawing item, int order)
    {
        var b = item.Bounds;
        string kind = item.Line ? "line" : item.Image != null || item.Text != null ? "frame" : item.Shape switch
        {
            ShapeKind.Ellipse => "ellipse", ShapeKind.Diamond or ShapeKind.Triangle or ShapeKind.Polygon => "polygon",
            ShapeKind.Polyline => "polyline", _ => "rect",
        };
        var element = new XElement(Draw + kind, new XAttribute(Draw + "name", $"{Clean(item.Name)} {order + 1}"),
            new XAttribute(Draw + "style-name", GraphicStyle(item)), new XAttribute(Draw + "z-index", order));
        if (item.Line)
        {
            element.Add(new XAttribute(Svg + "x1", Mm(b.Left)), new XAttribute(Svg + "x2", Mm(b.Right)),
                new XAttribute(Svg + "y1", Mm(item.Reverse ? b.Bottom : b.Top)), new XAttribute(Svg + "y2", Mm(item.Reverse ? b.Top : b.Bottom)));
            return element;
        }
        element.Add(new XAttribute(Svg + "width", Mm(b.Width)), new XAttribute(Svg + "height", Mm(b.Height)));
        if (item.Options is { Angle: var angle } && angle != 0 && double.IsFinite(angle))
        {
            // ODF 旋转使用弧度且相对左上角，需要把旋转中心移回文本框中心。
            double radians = -(angle % 360) * Math.PI / 180;
            double x = b.Left + (b.Width * (1 - Math.Cos(radians)) - b.Height * Math.Sin(radians)) / 2;
            double y = b.Top + (b.Height * (1 - Math.Cos(radians)) + b.Width * Math.Sin(radians)) / 2;
            element.Add(new XAttribute(Draw + "transform", $"rotate ({N(radians)}) translate ({Mm(x)} {Mm(y)})"));
        }
        else element.Add(new XAttribute(Svg + "x", Mm(b.Left)), new XAttribute(Svg + "y", Mm(b.Top)));
        if (item.Shape is ShapeKind.Polyline or ShapeKind.Polygon)
            OfficeShapeGeometry.SetOdfPoints(element, item.Points ?? []);
        else if (kind == "polygon")
            element.Add(new XAttribute(Svg + "viewBox", "0 0 100 100"), new XAttribute(Draw + "points",
                item.Shape == ShapeKind.Triangle ? "50,0 100,100 0,100" : "50,0 100,50 50,100 0,50"));
        if (item.Shape == ShapeKind.RoundedRectangle)
            element.Add(new XAttribute(Draw + "corner-radius", Mm(Math.Min(b.Width, b.Height) / 6)));
        if (item.Image is { } path)
            element.Add(new XElement(Draw + "image", new XAttribute(Link + "href", path), new XAttribute(Link + "type", "simple"),
                new XAttribute(Link + "show", "embed"), new XAttribute(Link + "actuate", "onLoad"), new XAttribute(Draw + "mime-type", package.Images[path])));
        else if (item.Text is { } text)
        {
            string style = ParagraphStyle(item);
            var box = new XElement(Draw + "text-box");
            foreach (string line in Clean(text).ReplaceLineEndings("\n").Split('\n')) box.Add(Paragraph(style, line));
            element.Add(box);
        }
        return element;
    }

    /// <summary>以 ODF 的空格及制表符元素保留前后空白和连续空格。</summary>
    /// <param name="style">段落样式名。</param>
    /// <param name="line">不含换行的文字。</param>
    /// <returns>可编辑的段落。</returns>
    private static XElement Paragraph(string style, string line)
    {
        var paragraph = new XElement(Text + "p", new XAttribute(Text + "style-name", style));
        for (int i = 0; i < line.Length;)
        {
            int start = i;
            if (line[i] == '\t') { paragraph.Add(new XElement(Text + "tab")); i++; }
            else if (line[i] == ' ')
            {
                while (i < line.Length && line[i] == ' ') i++;
                paragraph.Add(new XElement(Text + "s", new XAttribute(Text + "c", i - start)));
            }
            else
            {
                while (i < line.Length && line[i] is not (' ' or '\t')) i++;
                paragraph.Add(line[start..i]);
            }
        }
        return paragraph;
    }

    /// <summary>构造图形样式，文字框关闭自动增高以保留准备阶段尺寸。</summary>
    /// <param name="item">待写入对象。</param>
    /// <returns>已登记的图形样式名。</returns>
    private string GraphicStyle(SlideDrawing item)
    {
        string? background = SlideDrawing.Color(item.Fill), stroke = SlideDrawing.Color(item.Stroke);
        var properties = new XElement(Style + "graphic-properties",
            new XAttribute(Draw + "fill", background is null ? "none" : "solid"),
            new XAttribute(Draw + "stroke", stroke is null ? "none" : item.Dashed ? "dash" : "solid"));
        if (background != null) properties.Add(new XAttribute(Draw + "fill-color", "#" + background));
        if (stroke != null) properties.Add(new XAttribute(Svg + "stroke-color", "#" + stroke), new XAttribute(Svg + "stroke-width", Mm(Math.Max(0, item.Width))));
        if (item.Dashed) properties.Add(new XAttribute(Draw + "stroke-dash", "Dashed"));
        if (item.Opacity < 1) properties.Add(new XAttribute(Draw + "image-opacity", N(item.Opacity * 100) + "%"));
        if (item.Text != null)
        {
            string vertical = item.Options?.VerticalAlignment switch { TextVerticalAlignment.Center => "middle", TextVerticalAlignment.Bottom => "bottom", _ => "top" };
            properties.Add(new XAttribute(Fo + "padding", "0mm"), new XAttribute(Draw + "auto-grow-height", "false"),
                new XAttribute(Draw + "textarea-vertical-align", vertical),
                new XAttribute(Fo + "wrap-option", item.Options?.WordWrap == false ? "no-wrap" : "wrap"));
        }
        return Register("graphic", properties);
    }

    /// <summary>同步西文和东亚字体属性，避免中文字体回退到页面主题。</summary>
    /// <param name="item">文字框。</param>
    /// <returns>可重复引用的段落样式名。</returns>
    private string ParagraphStyle(SlideDrawing item)
    {
        string alignment = item.Options?.HorizontalAlignment switch { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "end", _ => "start" };
        var paragraph = new XElement(Style + "paragraph-properties", new XAttribute(Fo + "text-align", alignment), new XAttribute(Fo + "margin", "0mm"));
        var text = new XElement(Style + "text-properties", new XAttribute(Fo + "color", "#" + (SlideDrawing.Color(item.Style?.Foreground) ?? "000000")));
        foreach (var ns in new[] { Fo, Style })
        {
            string suffix = ns == Fo ? "" : "-asian";
            text.Add(new XAttribute(ns + ("font-size" + suffix), N(item.FontSize) + "pt"),
                new XAttribute(ns + ("font-weight" + suffix), item.Style?.Bold == true ? "bold" : "normal"),
                new XAttribute(ns + ("font-style" + suffix), item.Style?.Italic == true ? "italic" : "normal"));
            if (!string.IsNullOrWhiteSpace(item.Style?.FontFamily))
                text.Add(new XAttribute(ns + ("font-family" + suffix), Clean(item.Style.FontFamily)));
        }
        return Register("paragraph", paragraph, text);
    }

    /// <summary>以属性内容去重，同一文稿中相同样式只登记一次。</summary>
    /// <param name="family">ODF 样式族。</param>
    /// <param name="properties">样式定义。</param>
    /// <returns>唯一的样式名。</returns>
    private string Register(string family, params XElement[] properties)
    {
        var style = new XElement(Style + "style", new XAttribute(Style + "family", family), properties);
        string key = style.ToString(SaveOptions.DisableFormatting);
        if (_styleNames.TryGetValue(key, out string? existing)) return existing;
        string name = $"Style{_styleNames.Count + 1}";
        _styleNames.Add(key, name);
        style.SetAttributeValue(Style + "name", name);
        _styles.Add(style);
        return name;
    }

    /// <summary>创建带版本及稳定命名空间前缀的 ODF 根元素。</summary>
    /// <param name="name">根元素本地名。</param>
    /// <param name="content">子元素。</param>
    /// <returns>文档根。</returns>
    private static XElement Root(string name, params XElement[] content) => new(Office + name,
        new XAttribute(XNamespace.Xmlns + "office", Office), new XAttribute(XNamespace.Xmlns + "draw", Draw),
        new XAttribute(XNamespace.Xmlns + "text", Text), new XAttribute(XNamespace.Xmlns + "style", Style),
        new XAttribute(XNamespace.Xmlns + "fo", Fo), new XAttribute(XNamespace.Xmlns + "svg", Svg),
        new XAttribute(XNamespace.Xmlns + "meta", Meta), new XAttribute(XNamespace.Xmlns + "dc", Dc),
        new XAttribute(XNamespace.Xmlns + "xlink", Link), new XAttribute(Office + "version", "1.3"), content);

    /// <summary>声明一个包内条目。</summary>
    /// <param name="path">包内路径。</param>
    /// <param name="mime">媒体类型。</param>
    /// <returns>清单项目。</returns>
    private static XElement Entry(string path, string mime) => new(Manifest + "file-entry",
        new XAttribute(Manifest + "full-path", path), new XAttribute(Manifest + "media-type", mime));

    /// <summary>将数值转换为毫米单位的尺寸。</summary>
    /// <param name="value">毫米值。</param>
    /// <returns>ODF 尺寸。</returns>
    private static string Mm(double value) => N(value) + "mm";

    /// <summary>不随主机区域变化的十进制表示。</summary>
    /// <param name="value">有限数值。</param>
    /// <returns>数值字符串。</returns>
    private static string N(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
