using System.Xml.Linq;
using ArtsReport.Layout;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>把独立图片框写为表锚定的原生绘图，顺序与图片源层序一致，不占用业务单元格。</summary>
internal static class OdsDrawingWriter
{
    /// <summary>物化无子级层序的绝对毫米几何，供条码模块、文字框、组件底色和形状复用。</summary>
    /// <param name="name">调用方控制的draw元素名称。</param>
    /// <param name="bounds">已验证毫米范围。</param>
    /// <param name="style">本工作簿中已登记的图形样式。</param>
    /// <returns>按固定属性顺序生成的原生几何元素。</returns>
    internal static XElement Geometry(XName name, LayoutRectangle bounds, string style) => new(name, new XAttribute(Draw + "style-name", style),
        new XAttribute(Svg + "x", N(bounds.Left) + "mm"), new XAttribute(Svg + "y", N(bounds.Top) + "mm"),
        new XAttribute(Svg + "width", N(bounds.Width) + "mm"), new XAttribute(Svg + "height", N(bounds.Height) + "mm"));

    /// <summary>物化图片框；与其他绘图共用零基层序，xlink仅指向本次包内已验证资源。</summary>
    /// <param name="image">已经验证的图片计划。</param>
    /// <param name="styles">工作簿唯一样式目录，跨页复用相同graphic定义。</param>
    /// <param name="sheetNumber">一基工作表序号，用于生成稳定且唯一的图片名。</param>
    /// <param name="index">零基混合绘图序号。</param>
    /// <returns>独立前景图片框。</returns>
    internal static XElement Image(OdsImageFrame image, OdsStyleCatalog styles, int sheetNumber, int index) =>
            new(Draw + "frame", new XAttribute(Draw + "name", $"Picture{sheetNumber}_{index + 1}"),
                new XAttribute(Draw + "style-name", styles.Image(image.Clip, image.Grayscale, image.Transparency)), new XAttribute(Draw + "z-index", index), new XAttribute(Table + "table-background", "false"),
                new XAttribute(Svg + "x", N(image.Bounds.Left) + "mm"), new XAttribute(Svg + "y", N(image.Bounds.Top) + "mm"),
                new XAttribute(Svg + "width", N(image.Bounds.Width) + "mm"), new XAttribute(Svg + "height", N(image.Bounds.Height) + "mm"),
                new XElement(Draw + "image", new XAttribute(XLink + "href", image.Resource.Path), new XAttribute(XLink + "type", "simple"),
                    new XAttribute(XLink + "show", "embed"), new XAttribute(XLink + "actuate", "onLoad"), new XAttribute(Draw + "mime-type", image.Resource.Mime)));

    /// <summary>在列行之前写统一混合绘图，复制计划元素以保持计划自身的所有权。</summary>
    /// <param name="drawings">已经按源顺序物化的图层。</param>
    /// <param name="token">各图层之间合作取消。</param>
    /// <returns>原生table:shapes。</returns>
    internal static XElement Build(IReadOnlyList<OdsDrawing> drawings, CancellationToken token)
    {
        XElement shapes = new(Table + "shapes");
        foreach (OdsDrawing drawing in drawings) { token.ThrowIfCancellationRequested(); shapes.Add(new XElement(drawing.Element)); }
        return shapes;
    }
}
