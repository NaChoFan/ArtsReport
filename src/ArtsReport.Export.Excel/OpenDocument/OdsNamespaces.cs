using System.Globalization;
using System.Xml.Linq;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>集中保存ODF规范命名空间和跨部件一致的物理数值格式。</summary>
internal static class OdsNamespaces
{
    internal static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    internal static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    internal static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    internal static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    internal static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    internal static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    internal static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
    internal static readonly XNamespace Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    internal static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    internal static readonly XNamespace Of = "urn:oasis:names:tc:opendocument:xmlns:of:1.2";
    internal static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    internal static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    internal static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    /// <summary>输出不受宿主区域设置影响的有限毫米/磅数值，最多保留六位小数。</summary>
    /// <param name="value">已按布局规范确定的数值。</param>
    /// <returns>ODF可解析的十进制文本。</returns>
    internal static string N(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>创建带版本和固定前缀的ODF文档根节点，避免每个子元素生成不稳定临时前缀。</summary>
    /// <param name="name">office命名空间内的根元素本地名。</param>
    /// <returns>调用方可添加规范子元素的根节点。</returns>
    internal static XElement Root(string name) => new(Office + name,
        new XAttribute(XNamespace.Xmlns + "office", Office), new XAttribute(XNamespace.Xmlns + "table", Table),
        new XAttribute(XNamespace.Xmlns + "text", Text), new XAttribute(XNamespace.Xmlns + "style", Style),
        new XAttribute(XNamespace.Xmlns + "fo", Fo), new XAttribute(XNamespace.Xmlns + "number", Number),
        new XAttribute(XNamespace.Xmlns + "meta", Meta), new XAttribute(XNamespace.Xmlns + "dc", Dc), new XAttribute(XNamespace.Xmlns + "of", Of),
        new XAttribute(XNamespace.Xmlns + "draw", Draw), new XAttribute(XNamespace.Xmlns + "svg", Svg), new XAttribute(XNamespace.Xmlns + "xlink", XLink),
        new XAttribute(Office + "version", "1.3"));
}
