using System.Collections.ObjectModel;
using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport.Prepared;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>读取原生XML/Gzip FPX结构并展开别名属性差量；不重查数据、执行脚本或将任意XML当作完成布局。</summary>
public sealed class FpxPreparedXmlReader
{
    /// <summary>从流当前位置读取，兼容不可定位流且不关闭调用方流；返回结构视图而不是可直接打印的Report布局。</summary>
    /// <param name="stream">宿主明确提供的FPX输入流，不接受地址或文件路径。</param>
    /// <param name="options">本次读取限额，省略使用保守默认值；开始时复制限额。</param>
    /// <param name="cancellationToken">合作取消，不在失败时发布部分结果。</param>
    /// <returns>源XML、保留的资源元数据和独立的准备页节点。</returns>
    /// <exception cref="InvalidDataException">协议结构/别名/压缩正文无效或超过输入、解压、XML展开限额。</exception>
    public async Task<FpxPreparedXmlDocument> ReadAsync(Stream stream, FpxReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream); cancellationToken.ThrowIfCancellationRequested();
        if (!stream.CanRead) throw new ArgumentException("FPX输入流不可读取。", nameof(stream));
        FpxReadBudget budget = new(options ?? new());
        XDocument source = await FpxXmlInput.ReadAsync(stream, budget, cancellationToken).ConfigureAwait(false);
        XElement root = source.Root ?? throw new InvalidDataException("FPX缺少文档根。");
        if (root.Name != "preparedreport") throw FpxDiagnostics.At("输入不是原生FPX准备结果，不能将模板当作预处理页面", root);
        XElement pages = GetSection(root, "pages", true)!;
        Dictionary<string, XElement> prototypes = BuildSourceIndex(GetSection(root, "sourcepages", false), cancellationToken);
        Dictionary<string, XElement> aliases = ReadAliases(GetSection(root, "dictionary", false), prototypes, cancellationToken);
        List<FpxPreparedXmlNode> expanded = [];
        foreach (XElement page in pages.Elements())
        {
            FpxPreparedXmlNode node = Expand(page, aliases, budget, cancellationToken);
            if (node.TypeName != "ReportPage") throw FpxDiagnostics.At("FPX准备页没有解析为ReportPage", page);
            expanded.Add(node);
        }
        cancellationToken.ThrowIfCancellationRequested();
        // 自有目录和页面共用结构与字符限额，目录不参与商业源对象别名展开。
        XElement? outlines = GetSection(root, FpxOutlineSnapshot.Section, false);
        return new(source, expanded.AsReadOnly())
        {
            OutlineSnapshot = outlines is null ? null : Expand(outlines, [], budget, cancellationToken),
        };
    }

    private static XElement? GetSection(XElement root, string name, bool required)
    {
        XElement[] matches = root.Elements(name).Take(2).ToArray();
        if (matches.Length > 1 || required && matches.Length == 0) throw FpxDiagnostics.At("FPX缺少必要分区或存在重复分区", matches.LastOrDefault() ?? root);
        if (matches.Length == 1 && matches[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw FpxDiagnostics.At("FPX对象分区不允许混入正文", matches[0]);
        return matches.FirstOrDefault();
    }

    private static Dictionary<string, XElement> BuildSourceIndex(XElement? sourcePages, CancellationToken token)
    {
        Dictionary<string, XElement> index = new(StringComparer.Ordinal);
        int pageNumber = 0;
        foreach (XElement page in sourcePages?.Elements() ?? [])
        {
            token.ThrowIfCancellationRequested();
            if (page.Name != "ReportPage") throw FpxDiagnostics.At("FPX源页必须使用具体ReportPage类型", page);
            string key = "Page" + (pageNumber++).ToString(CultureInfo.InvariantCulture);
            index.Add(key, page);
            foreach (XElement child in page.Descendants())
            {
                token.ThrowIfCancellationRequested();
                string? name = (string?)child.Attribute("Name");
                if (!string.IsNullOrEmpty(name) && !index.TryAdd(key + "." + name, child))
                    throw FpxDiagnostics.At("FPX源对象名称重复，无法唯一展开别名", child);
            }
        }
        return index;
    }

    private static Dictionary<string, XElement> ReadAliases(XElement? dictionary, Dictionary<string, XElement> sources, CancellationToken token)
    {
        Dictionary<string, XElement> aliases = new(StringComparer.Ordinal);
        foreach (XElement entry in dictionary?.Elements() ?? [])
        {
            token.ThrowIfCancellationRequested();
            string? reference = (string?)entry.Attribute("name");
            if (string.IsNullOrWhiteSpace(reference) || !sources.TryGetValue(reference, out XElement? prototype) || entry.HasElements || !string.IsNullOrWhiteSpace(entry.Value) ||
                !aliases.TryAdd(entry.Name.LocalName, prototype)) throw FpxDiagnostics.At("FPX字典重复、引用缺失或结构无效", entry);
        }
        return aliases;
    }

    private static FpxPreparedXmlNode Expand(XElement element, Dictionary<string, XElement> aliases, FpxReadBudget budget, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { return ExpandCore(element, aliases, budget, token); }
        catch (InvalidDataException error) when (!error.Data.Contains("FpxLineNumber"))
        { throw FpxDiagnostics.At(error.Message, element, error); }
    }

    private static FpxPreparedXmlNode ExpandCore(XElement element, Dictionary<string, XElement> aliases, FpxReadBudget budget, CancellationToken token)
    {
        budget.ExpandedNode();
        aliases.TryGetValue(element.Name.LocalName, out XElement? prototype);
        string typeName = prototype?.Name.LocalName ?? element.Name.LocalName;
        if (prototype is not null && aliases.ContainsKey(typeName)) throw FpxDiagnostics.At("FPX源对象类型与别名冲突，不能递归猜测类型", element);
        Dictionary<XName, string> attributes = [];
        foreach (XAttribute attribute in prototype?.Attributes() ?? []) attributes.Add(attribute.Name, attribute.Value);
        foreach (XAttribute attribute in element.Attributes()) attributes[attribute.Name] = attribute.Value;
        string text = string.Concat(element.Nodes().OfType<XText>().Select(item => item.Value));
        budget.Characters(typeName.Length + (long)text.Length);
        foreach (var attribute in attributes) budget.Characters(attribute.Key.ToString().Length + (long)attribute.Value.Length);
        List<FpxPreparedXmlNode> children = [];
        // 只展开运行节点的孩子；复杂源属性保留SourcePrototype交给组件解码，不重复导入模板带。
        foreach (XElement child in element.Elements()) children.Add(Expand(child, aliases, budget, token));
        return new(typeName, new ReadOnlyDictionary<XName, string>(attributes), text, children.AsReadOnly(), prototype, element);
    }
}
