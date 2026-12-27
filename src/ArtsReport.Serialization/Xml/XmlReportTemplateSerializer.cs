using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Serialization;

/// <summary>
/// 提供 XML 报表模板读写能力。
/// </summary>
public sealed class XmlReportTemplateSerializer : IReportTemplateSerializer
{
    /// <inheritdoc />
    public TemplateFormat Format => TemplateFormat.Xml;

    /// <inheritdoc />
    public bool CanRead(Stream stream, string? fileName = null)
    {
        TemplateFormat fileFormat = TemplateFormatDetector.DetectByFileName(fileName);

        if (fileFormat != TemplateFormat.Auto)
        {
            return fileFormat == TemplateFormat.Xml;
        }

        return TemplateFormatDetector.DetectByContent(stream) == TemplateFormat.Xml;
    }

    /// <inheritdoc />
    public Task<ReportDocument> ReadAsync(Stream stream, ReportLoadOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            // 旧格式依赖保留纯空白文本；Reader和DOM都必须明确保留，不能把空白参数改成空串。
            // 不关闭宿主流，也不允许DTD/外部实体，避免模板读取访问外部资源。
            using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                IgnoreWhitespace = false,
                CloseInput = false,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            });
            XElement element = XElement.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
            if (element.Name != "ReportDocument") throw new InvalidOperationException("XML模板根节点必须为ReportDocument。");
            // 先检查参数XML的层级，再进入生成的递归读器，避免恶意深度先耗尽调用栈。
            int parameters = 0;
            foreach (XElement parameter in element.Descendants("ReportParameter"))
                if (++parameters > ReportParameterTree.MaximumNodes || parameter.Ancestors("ReportParameter").Take(ReportParameterTree.MaximumDepth).Count() >= ReportParameterTree.MaximumDepth)
                    throw new InvalidOperationException("XML参数树超过深度或节点预算。");
            return Task.FromResult(ReportXmlCodec.R_ReportDocument(element)
                ?? throw new ReportTemplateSerializationException("XML 模板内容为空，无法读取报表。"));
        }
        catch (Exception exception) when (exception is InvalidOperationException or XmlException or FormatException or OverflowException or ArgumentException)
        {
            throw new ReportTemplateSerializationException($"XML 模板格式无效，无法读取报表：{exception.Message}", exception);
        }
    }

    /// <inheritdoc />
    public Task WriteAsync(ReportDocument report, Stream stream, ReportSaveOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        XmlWriterSettings settings = new()
        {
            Async = false,
            Indent = options.WriteIndented,
            // CR以字符实体保存，避免XML标准换行规范化把CR/CRLF改成LF或把LF改为平台换行。
            NewLineHandling = NewLineHandling.Entitize,
        };

        using XmlWriter writer = XmlWriter.Create(stream, settings);
        XElement root = ReportXmlCodec.W_ReportDocument(report, "ReportDocument");
        root.SetAttributeValue(XNamespace.Xmlns + "xsi", XmlCodecPrimitives.Xsi.NamespaceName);
        root.SetAttributeValue(XNamespace.Xmlns + "xsd", "http://www.w3.org/2001/XMLSchema");
        root.Save(writer);

        return Task.CompletedTask;
    }
}
