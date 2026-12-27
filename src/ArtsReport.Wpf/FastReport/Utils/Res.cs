using ArtsReport.Scripting.DisplayRules;
using System.Xml;
using System.Xml.Linq;

namespace FastReport.Utils;

/// <summary>读取旧宿主本地 FRL 中的窗口和页码文本。未提供的文本沿用产品中文资源。</summary>
public static class Res
{
    private static volatile XElement? _locale;

    /// <summary>安全读取本地语言包，文件读取或解析失败时保留此前加载的资源。</summary>
    /// <param name="fileName">宿主提供的 FRL 文件路径。</param>
    /// <exception cref="XmlException">语言包不是有效 XML 或包含外部文档声明。</exception>
    public static void LoadLocale(string fileName)
    {
        using var stream = File.OpenRead(fileName);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 << 20
        });
        _locale = XElement.Load(reader);
    }

    /// <summary>沿 FRL 分组读取窗口文本，仅将非空属性作为普通文字使用。</summary>
    /// <param name="fallback">资源缺失时使用的产品中文文本。</param>
    /// <param name="path">从语言根节点向下的资源名称。</param>
    /// <returns>对应的 Text 属性或默认文本。</returns>
    internal static string GetText(string fallback, params string[] path) => ReadText(_locale, fallback, path);

    /// <summary>为本次准备冻结同一份语言包的两种页码文本，避免多页输出过程中切换资源。</summary>
    /// <returns>接受逻辑页码和可选总页数的格式化方法。未安装 FRL 时采用产品的中文资源。</returns>
    internal static Func<int, int?, string> CreatePageNumberFormatter() => GetPageNumberFormats().Format;

    /// <summary>同步提供设计器和准备入口所用的文字，只传出页码资源，不传递本机路径或整个语言包。</summary>
    /// <returns>来自同一份语言资源的两段页码文本。</returns>
    internal static NativePageNumberFormats GetPageNumberFormats()
    {
        XElement? locale = _locale;
        return new(ReadText(locale, "", "Misc", "PageN"), ReadText(locale, "", "Misc", "PageNofM"));
    }

    /// <summary>在给定的只读资源树上按分组逐级查找，缺失或空白文本采用调用方指定的默认显示值。</summary>
    /// <param name="current">读取起点，尚未加载语言包时为空。</param>
    /// <param name="fallback">本项默认文字。</param>
    /// <param name="path">资源分组路径。</param>
    /// <returns>资源文字或默认显示值。</returns>
    private static string ReadText(XElement? current, string fallback, params string[] path)
    {
        foreach (string key in path) current = current?.Element(key);
        string? value = current?.Attribute("Text")?.Value;
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
