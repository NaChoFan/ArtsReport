using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供安全的 XML 数据源解析能力，禁止 DTD/XXE，支持元素路径定位、属性提取及嵌套字段绑定。
/// </summary>
public sealed class XmlDataSourceResolver : IReportDataSourceResolver
{
    /// <inheritdoc />
    public bool CanResolve(ReportDataSource dataSource)
    {
        return dataSource.Kind == ReportDataSourceKind.Xml;
    }

    /// <inheritdoc />
    public async Task<ReportDataTable> ResolveAsync(
        ReportDataSource dataSource,
        ReportDataResolveOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        string xml = options.InlineXmlSources.TryGetValue(dataSource.Name, out string? inline)
            ? inline ?? throw new ReportDataSourceException($"数据源 {dataSource.Name} 的运行时 XML 正文不能为 null。")
            : await ReadXmlAsync(dataSource, cancellationToken).ConfigureAwait(false);

        return ResolveXmlContent(dataSource, xml, dataSource.Query, cancellationToken);
    }

    /// <summary>
    /// 将 XML 正文按查询路径解析为运行时数据表，供 XML 与 REST 数据源解析器复用。
    /// </summary>
    internal ReportDataTable ResolveXmlContent(
        ReportDataSource dataSource,
        string xml,
        string? queryPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        XDocument document = ParseDocumentSafely(xml, dataSource.Name);
        if (document.Root is null)
        {
            return new ReportDataTable(dataSource.Name, []);
        }

        IReadOnlyList<XElement> rowElements = SelectRowElements(document.Root, queryPath);
        ReportFieldBindings fieldBindings = ReportFieldBindings.Create(dataSource, cancellationToken);
        List<ReportDataRow> rows = [];

        foreach (XElement element in rowElements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(CreateRow(element, dataSource.Name, fieldBindings, cancellationToken));
        }

        return new ReportDataTable(dataSource.Name, rows);
    }

    private static async Task<string> ReadXmlAsync(ReportDataSource dataSource, CancellationToken cancellationToken)
    {
        if (File.Exists(dataSource.Source))
        {
            return await File.ReadAllTextAsync(dataSource.Source, cancellationToken).ConfigureAwait(false);
        }

        return dataSource.Source;
    }

    private static XDocument ParseDocumentSafely(string xml, string sourceName)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            throw new ReportDataSourceException($"数据源 {sourceName} 的 XML 内容不能为空。");
        }

        try
        {
            XmlReaderSettings settings = new()
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            using StringReader stringReader = new(xml);
            using XmlReader reader = XmlReader.Create(stringReader, settings);
            return XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException exception)
        {
            throw new ReportDataSourceException($"数据源 {sourceName} 的 XML 内容无效。", exception);
        }
    }

    private static IReadOnlyList<XElement> SelectRowElements(XElement root, string? queryPath)
    {
        if (string.IsNullOrWhiteSpace(queryPath))
        {
            List<XElement> children = root.Elements().ToList();
            return children.Count > 0 ? children : [root];
        }

        string[] segments = queryPath.Split(['/', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return [root];
        }

        int start = segments[0].Equals(root.Name.LocalName, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        List<XElement> current = [root];

        for (int i = start; i < segments.Length; i++)
        {
            string segment = segments[i];
            List<XElement> next = [];
            foreach (XElement node in current)
            {
                foreach (XElement child in node.Elements())
                {
                    if (child.Name.LocalName.Equals(segment, StringComparison.OrdinalIgnoreCase))
                    {
                        next.Add(child);
                    }
                }
            }

            current = next;
            if (current.Count == 0) break;
        }

        return current;
    }

    private static ReportDataRow CreateRow(
        XElement element,
        string sourceName,
        ReportFieldBindings fieldBindings,
        CancellationToken cancellationToken)
    {
        Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);

        foreach (XAttribute attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration) continue;
            string localName = attribute.Name.LocalName;
            string attrKey = "@" + localName;

            fieldBindings.Direct.TryGetValue(attrKey, out ReportDataField? attrField);
            if (attrField is null) fieldBindings.Direct.TryGetValue(localName, out attrField);

            object? parsed = TextScalarValueParser.Parse(attribute.Value, attrField, sourceName);
            values[attrKey] = parsed;
            values.TryAdd(localName, parsed);
        }

        List<XElement> childElements = element.Elements().ToList();
        if (childElements.Count == 0)
        {
            fieldBindings.Direct.TryGetValue("Value", out ReportDataField? valueField);
            values["Value"] = TextScalarValueParser.Parse(element.Value, valueField, sourceName);
        }
        else
        {
            foreach (XElement child in childElements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string childName = child.Name.LocalName;
                if (child.HasElements) continue;
                fieldBindings.Direct.TryGetValue(childName, out ReportDataField? field);
                values[childName] = TextScalarValueParser.Parse(child.Value, field, sourceName);
            }
        }

        foreach (ReportPathBinding pathBinding in fieldBindings.Paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? rawValue = ResolveNestedValue(element, pathBinding.Segments);
            object? parsed = TextScalarValueParser.Parse(rawValue, pathBinding.Field, sourceName);
            values[pathBinding.Path] = parsed;
            if (pathBinding.BindAlias) values[pathBinding.Field.Name] = parsed;
        }

        return new ReportDataRow(values);
    }

    private static string? ResolveNestedValue(XElement root, string[] segments)
    {
        XElement current = root;
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.StartsWith('@') && i == segments.Length - 1)
            {
                string attrName = segment[1..];
                XAttribute? attribute = current.Attributes()
                    .FirstOrDefault(a => !a.IsNamespaceDeclaration && a.Name.LocalName.Equals(attrName, StringComparison.OrdinalIgnoreCase));
                return attribute?.Value;
            }

            XElement? next = current.Elements()
                .FirstOrDefault(e => e.Name.LocalName.Equals(segment, StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                if (i == segments.Length - 1)
                {
                    XAttribute? fallbackAttr = current.Attributes()
                        .FirstOrDefault(a => !a.IsNamespaceDeclaration && a.Name.LocalName.Equals(segment, StringComparison.OrdinalIgnoreCase));
                    return fallbackAttr?.Value;
                }

                return null;
            }

            current = next;
        }

        return current.Value;
    }
}
