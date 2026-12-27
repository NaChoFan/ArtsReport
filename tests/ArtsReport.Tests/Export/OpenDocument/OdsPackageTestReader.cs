using System.IO.Compression;
using System.Xml.Linq;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>在一个测试查询视图中保留content/styles两个真实文档根与作用域，支持跨部件引用断言。</summary>
internal static class OdsPackageTestReader
{
    /// <summary>按完整RFC优先、标准语言/文字体系/地区后备的规则读取实际声明，不补当前线程默认区域。</summary>
    /// <param name="style">真实原生数据样式。</param>
    /// <returns>显式区域标识；没有区域时为null。</returns>
    internal static string? CultureName(XElement style)
    {
        XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
        if (style.Attribute(number + "rfc-language-tag") is XAttribute rfc) return rfc.Value;
        string? language = style.Attribute(number + "language")?.Value, country = style.Attribute(number + "country")?.Value;
        if (language is null || country is null) return null;
        string? script = style.Attribute(number + "script")?.Value;
        return language + "-" + (script is null ? "" : script + "-") + country;
    }

    /// <summary>读取实际压缩包的两个XML根；package只是测试视图，不搬移定义或作为ODF序列化/schema输入。</summary>
    /// <param name="bytes">产品实际生成的ODS包。</param>
    /// <returns>保留两个部件内部层级的独立查询文档。</returns>
    internal static XDocument Read(byte[] bytes)
    {
        using ZipArchive zip = new(new MemoryStream(bytes));
        XElement package = new("package");
        foreach (string part in new[] { "content.xml", "styles.xml" })
        {
            using Stream input = zip.GetEntry(part)!.Open();
            package.Add(XDocument.Load(input).Root!);
        }
        return new(package);
    }
}
