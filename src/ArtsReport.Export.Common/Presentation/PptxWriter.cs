using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using static ArtsReport.Export.Common.Presentation.PresentationPackage;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>将物理报表页写为具有母版、空白版式、主题和独立媒体关系的 PresentationML 文稿。</summary>
internal sealed class PptxWriter(PresentationPackage package)
{
    /// <summary>PowerPoint 演示文稿的标准媒体类型。</summary>
    internal const string Mime = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
    private const string PartMime = "application/vnd.openxmlformats-officedocument.presentationml.";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private double _scale;
    private double _offsetX;
    private double _offsetY;

    /// <summary>构建包入口、元数据、公共版式和所有物理页面。</summary>
    /// <param name="context">报表元数据。</param>
    /// <param name="pages">过滤后的分页结果，至少包含一页。</param>
    internal void Write(RenderContext context, IReadOnlyList<ReportLayoutPage> pages)
    {
        package.Xml("_rels/.rels", new(Rel + "Relationships",
            Relationship(1, "officeDocument", "ppt/presentation.xml"),
            Relationship(2, "metadata/core-properties", "docProps/core.xml", Rel)));
        package.Xml("docProps/core.xml", new(Cp + "coreProperties",
            new XAttribute(XNamespace.Xmlns + "cp", Cp), new XAttribute(XNamespace.Xmlns + "dc", Dc),
            new XElement(Dc + "title", Clean(context.Title)), new XElement(Dc + "creator", Clean(context.Author)),
            new XElement(Dc + "subject", Clean(context.Subject)), new XElement(Cp + "keywords", Clean(context.Keywords))));
        var types = new XElement(Ct + "Types",
            Default("rels", "application/vnd.openxmlformats-package.relationships+xml"), Default("xml", "application/xml"),
            Default("jpg", "image/jpeg"), Default("png", "image/png"),
            Part("docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml"),
            Part("ppt/presentation.xml", PartMime + "presentation.main+xml"),
            Part("ppt/slideMasters/slideMaster1.xml", PartMime + "slideMaster+xml"),
            Part("ppt/slideLayouts/slideLayout1.xml", PartMime + "slideLayout+xml"),
            Part("ppt/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml"));
        WriteMaster();

        // PowerPoint 整份文稿只能指定一种纸张尺寸，按同一比例缩放并在 1 到 56 英寸范围内居中。
        double width = pages.Max(p => p.Width), height = pages.Max(p => p.Height);
        _scale = Math.Min(1, 1422.4 / Math.Max(width, height));
        width = Math.Max(25.4, width * _scale);
        height = Math.Max(25.4, height * _scale);
        var ids = new XElement(P + "sldIdLst");
        var relationships = new XElement(Rel + "Relationships", Relationship(1, "slideMaster", "slideMasters/slideMaster1.xml"));
        for (int i = 0; i < pages.Count; i++)
        {
            _offsetX = (width - pages[i].Width * _scale) / 2;
            _offsetY = (height - pages[i].Height * _scale) / 2;
            ids.Add(new XElement(P + "sldId", new XAttribute("id", i + 256), new XAttribute(R + "id", $"rId{i + 2}")));
            relationships.Add(Relationship(i + 2, "slide", $"slides/slide{i + 1}.xml"));
            types.Add(Part($"ppt/slides/slide{i + 1}.xml", PartMime + "slide+xml"));
            WriteSlide(i + 1, pages[i]);
        }
        package.Xml("ppt/presentation.xml", Root("presentation",
            new XElement(P + "sldMasterIdLst", new XElement(P + "sldMasterId",
                new XAttribute("id", 2147483648u), new XAttribute(R + "id", "rId1"))), ids,
            new XElement(P + "sldSz", new XAttribute("cx", Emu(width)), new XAttribute("cy", Emu(height))),
            new XElement(P + "notesSz", new XAttribute("cx", 6858000), new XAttribute("cy", 9144000))));
        package.Xml("ppt/_rels/presentation.xml.rels", relationships);
        package.Xml("[Content_Types].xml", types);
    }

    /// <summary>写入母版和双向关联的空白版式，供演示软件继续插入或编辑幻灯片。</summary>
    private void WriteMaster()
    {
        var colors = new XElement(P + "clrMap", new XAttribute("bg1", "lt1"), new XAttribute("tx1", "dk1"),
            new XAttribute("bg2", "lt2"), new XAttribute("tx2", "dk2"));
        foreach (string name in new[] { "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" })
            colors.Add(new XAttribute(name, name));
        package.Xml("ppt/slideMasters/slideMaster1.xml", Root("sldMaster", new XElement(P + "cSld", Tree()), colors,
            new XElement(P + "sldLayoutIdLst", new XElement(P + "sldLayoutId",
                new XAttribute("id", 2147483649u), new XAttribute(R + "id", "rId1")))));
        package.Xml("ppt/slideMasters/_rels/slideMaster1.xml.rels", new(Rel + "Relationships",
            Relationship(1, "slideLayout", "../slideLayouts/slideLayout1.xml"), Relationship(2, "theme", "../theme/theme1.xml")));
        package.Xml("ppt/slideLayouts/slideLayout1.xml", Root("sldLayout", new XAttribute("type", "blank"),
            new XAttribute("preserve", 1), new XElement(P + "cSld", new XAttribute("name", "空白"), Tree())));
        package.Xml("ppt/slideLayouts/_rels/slideLayout1.xml.rels", new(Rel + "Relationships",
            Relationship(1, "slideMaster", "../slideMasters/slideMaster1.xml")));
        package.Xml("ppt/theme/theme1.xml", Theme());
    }

    /// <summary>构建含主要和次要字体、完整色板及三组样式的主题。</summary>
    /// <returns>可供 DrawingML 引用的主题元素。</returns>
    private static XElement Theme()
    {
        string[] names = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
        string[] colors = ["000000", "FFFFFF", "263746", "F3F6F9", "0969DA", "2DA44E", "BF8700", "CF222E", "8250DF", "1B7C83", "0563C1", "954F72"];
        var palette = new XElement(A + "clrScheme", new XAttribute("name", "ArtsReport"));
        for (int i = 0; i < names.Length; i++)
            palette.Add(new XElement(A + names[i], new XElement(A + "srgbClr", new XAttribute("val", colors[i]))));
        var fonts = new XElement(A + "fontScheme", new XAttribute("name", "ArtsReport"));
        foreach (string font in new[] { "majorFont", "minorFont" })
            fonts.Add(new XElement(A + font, new XElement(A + "latin", new XAttribute("typeface", "Arial")),
                new XElement(A + "ea", new XAttribute("typeface", "Microsoft YaHei")), new XElement(A + "cs", new XAttribute("typeface", ""))));
        var paint = new XElement(A + "solidFill", new XElement(A + "schemeClr", new XAttribute("val", "phClr")));
        var formats = new XElement(A + "fmtScheme", new XAttribute("name", "ArtsReport"),
            new XElement(A + "fillStyleLst", Enumerable.Repeat(paint, 3)),
            new XElement(A + "lnStyleLst", Enumerable.Range(1, 3).Select(i => new XElement(A + "ln", new XAttribute("w", i * 12700), paint))),
            new XElement(A + "effectStyleLst", Enumerable.Repeat(new XElement(A + "effectStyle", new XElement(A + "effectLst")), 3)),
            new XElement(A + "bgFillStyleLst", Enumerable.Repeat(paint, 3)));
        return new(A + "theme", new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute("name", "ArtsReport"),
            new XElement(A + "themeElements", palette, fonts, formats));
    }

    /// <summary>写入一页并在当前页范围分配唯一的形状编号和图片关系。</summary>
    /// <param name="index">从一开始的幻灯片序号。</param>
    /// <param name="page">物理报表页。</param>
    private void WriteSlide(int index, ReportLayoutPage page)
    {
        var tree = Tree();
        var relationships = new XElement(Rel + "Relationships", Relationship(1, "slideLayout", "../slideLayouts/slideLayout1.xml"));
        int id = 1;
        foreach (var item in new SlideBuilder(package).Build(page))
        {
            package.Token.ThrowIfCancellationRequested();
            id++;
            var properties = new XElement(P + "cNvPr", new XAttribute("id", id), new XAttribute("name", $"{Clean(item.Name)} {id}"));
            if (item.Image is { } path)
            {
                relationships.Add(Relationship(id, "image", "../" + path["ppt/".Length..]));
                var blip = new XElement(A + "blip", new XAttribute(R + "embed", $"rId{id}"));
                if (item.Opacity < 1) blip.Add(new XElement(A + "alphaModFix", new XAttribute("amt", (int)Math.Round(item.Opacity * 100000))));
                tree.Add(new XElement(P + "pic",
                    new XElement(P + "nvPicPr", properties, new XElement(P + "cNvPicPr"), new XElement(P + "nvPr")),
                    new XElement(P + "blipFill", blip, new XElement(A + "stretch", new XElement(A + "fillRect"))), Geometry(item)));
            }
            else
            {
                var nonVisual = new XElement(P + "cNvSpPr");
                if (item.Text is not null) nonVisual.Add(new XAttribute("txBox", 1));
                tree.Add(new XElement(P + "sp",
                    new XElement(P + "nvSpPr", properties, nonVisual, new XElement(P + "nvPr")),
                    Geometry(item), item.Text is null ? null : Text(item)));
            }
        }
        package.Xml($"ppt/slides/slide{index}.xml", Root("sld", new XElement(P + "cSld", tree)));
        package.Xml($"ppt/slides/_rels/slide{index}.xml.rels", relationships);
    }

    /// <summary>将页面坐标和画笔转换为 DrawingML 的几何、填充及线宽。</summary>
    /// <param name="item">演示对象。</param>
    /// <returns>对象形状属性。</returns>
    private XElement Geometry(SlideDrawing item)
    {
        var b = item.Bounds;
        var transform = new XElement(A + "xfrm",
            new XElement(A + "off", new XAttribute("x", Emu(_offsetX + b.Left * _scale)), new XAttribute("y", Emu(_offsetY + b.Top * _scale))),
            new XElement(A + "ext", new XAttribute("cx", Emu(b.Width * _scale)), new XAttribute("cy", Emu(b.Height * _scale))));
        if (item.Reverse) transform.SetAttributeValue("flipV", 1);
        if (item.Options is { Angle: var angle } && angle != 0 && double.IsFinite(angle))
            transform.SetAttributeValue("rot", (int)Math.Round(angle % 360 * 60000));
        string kind = item.Line ? "line" : item.Shape switch
        {
            ShapeKind.RoundedRectangle => "roundRect", ShapeKind.Ellipse => "ellipse",
            ShapeKind.Triangle => "triangle", ShapeKind.Diamond => "diamond", _ => "rect",
        };
        var line = new XElement(A + "ln", new XAttribute("w", Math.Clamp(Emu(item.Width * _scale), 0, 20116800)), Paint(SlideDrawing.Color(item.Stroke)));
        if (item.Dashed) line.Add(new XElement(A + "prstDash", new XAttribute("val", "dash")));
        XElement geometry = item.Shape is ShapeKind.Polyline or ShapeKind.Polygon
            ? OfficeShapeGeometry.Drawing(item.Shape, item.Points ?? [])
            : new XElement(A + "prstGeom", new XAttribute("prst", kind), new XElement(A + "avLst"));
        return new(P + "spPr", transform, geometry, Paint(SlideDrawing.Color(item.Fill)), line);
    }

    /// <summary>保持原始换行、字体、颜色、水平及垂直对齐。</summary>
    /// <param name="item">可编辑的文本对象。</param>
    /// <returns>一个带独立段落的普通文本框。</returns>
    private XElement Text(SlideDrawing item)
    {
        string vertical = item.Options?.VerticalAlignment switch { TextVerticalAlignment.Center => "ctr", TextVerticalAlignment.Bottom => "b", _ => "t" };
        string horizontal = item.Options?.HorizontalAlignment switch { TextHorizontalAlignment.Center => "ctr", TextHorizontalAlignment.Right => "r", _ => "l" };
        var body = new XElement(P + "txBody", new XElement(A + "bodyPr",
            new XAttribute("anchor", vertical), new XAttribute("wrap", item.Options?.WordWrap == false ? "none" : "square"),
            new XAttribute("lIns", 0), new XAttribute("rIns", 0), new XAttribute("tIns", 0), new XAttribute("bIns", 0)), new XElement(A + "lstStyle"));
        var run = new XElement(A + "rPr", new XAttribute("sz", Math.Max(100, (int)Math.Round(item.FontSize * 100 * _scale))),
            new XAttribute("b", item.Style?.Bold == true), new XAttribute("i", item.Style?.Italic == true),
            Paint(SlideDrawing.Color(item.Style?.Foreground) ?? "000000"));
        if (!string.IsNullOrWhiteSpace(item.Style?.FontFamily))
        {
            string family = Clean(item.Style.FontFamily);
            run.Add(new XElement(A + "latin", new XAttribute("typeface", family)), new XElement(A + "ea", new XAttribute("typeface", family)));
        }
        foreach (string line in Clean(item.Text).ReplaceLineEndings("\n").Split('\n'))
            body.Add(new XElement(A + "p", new XElement(A + "pPr", new XAttribute("algn", horizontal)),
                new XElement(A + "r", run, new XElement(A + "t", line))));
        return body;
    }

    /// <summary>构造根分组，母版、版式及幻灯片使用同样的初始编号。</summary>
    /// <returns>可继续添加形状的对象树。</returns>
    private static XElement Tree() => new(P + "spTree", new XElement(P + "nvGrpSpPr",
        new XElement(P + "cNvPr", new XAttribute("id", 1), new XAttribute("name", "")), new XElement(P + "cNvGrpSpPr"),
        new XElement(P + "nvPr")), new XElement(P + "grpSpPr"));

    /// <summary>创建带有三种通用命名空间的页面部件。</summary>
    /// <param name="name">根元素名称。</param>
    /// <param name="content">属性及子节点。</param>
    /// <returns>带命名空间的根元素。</returns>
    private static XElement Root(string name, params object[] content) => new(P + name,
        new XAttribute(XNamespace.Xmlns + "p", P), new XAttribute(XNamespace.Xmlns + "a", A), new XAttribute(XNamespace.Xmlns + "r", R), content);

    /// <summary>返回实色填充或显式无填充。</summary>
    /// <param name="color">已校验颜色。</param>
    /// <returns>绘图颜色元素。</returns>
    private static XElement Paint(string? color) => color is null ? new(A + "noFill")
        : new(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", color)));

    /// <summary>将毫米尺寸转换为整数 EMU，拒绝超出 DrawingML 坐标范围的输入。</summary>
    /// <param name="mm">毫米。</param>
    /// <returns>文稿坐标。</returns>
    private static long Emu(double mm) => Math.Abs(mm) <= 7_620_000 ? (long)Math.Round(mm * 36000)
        : throw new ReportRenderingException("幻灯片坐标超出 DrawingML 可表示范围。");

    /// <summary>声明一个包内关系。</summary>
    /// <param name="id">源部件内唯一的编号。</param>
    /// <param name="type">关系类型。</param>
    /// <param name="target">相对目标。</param>
    /// <param name="prefix">关系类型命名空间。</param>
    /// <returns>关系条目。</returns>
    private static XElement Relationship(int id, string type, string target, XNamespace? prefix = null) => new(Rel + "Relationship",
        new XAttribute("Id", $"rId{id}"), new XAttribute("Type", $"{prefix ?? R}/{type}"), new XAttribute("Target", target));

    /// <summary>声明指定后缀对应的默认类型。</summary>
    /// <param name="extension">文件后缀。</param>
    /// <param name="type">媒体类型。</param>
    /// <returns>默认条目。</returns>
    private static XElement Default(string extension, string type) => new(Ct + "Default", new XAttribute("Extension", extension), new XAttribute("ContentType", type));

    /// <summary>声明部件路径对应的媒体类型。</summary>
    /// <param name="path">部件名称。</param>
    /// <param name="type">媒体类型。</param>
    /// <returns>部件条目。</returns>
    private static XElement Part(string path, string type) => new(Ct + "Override", new XAttribute("PartName", "/" + path), new XAttribute("ContentType", type));
}
