using System.Xml;
using System.Xml.Linq;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>有界读取与流式构造DOM，在分配每个节点前检查数量/深度，不在整树加载后才检查。</summary>
internal static class FpxXmlInput
{
    internal static async Task<XDocument> ReadAsync(Stream source, FpxReadBudget budget, CancellationToken token)
    {
        using MemoryStream bytes = await CopyBoundedAsync(source, budget.MaximumBytes, token).ConfigureAwait(false);
        using MemoryStream? expanded = await DecodeCompressionAsync(bytes, budget.MaximumBytes, token).ConfigureAwait(false);
        using XmlReader reader = XmlReader.Create(expanded ?? bytes, new XmlReaderSettings
        {
            Async = true, CloseInput = false, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = budget.MaximumBytes, IgnoreWhitespace = true, IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        });
        XDocument document = new(); Stack<XElement> parents = new();
        try
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        budget.InputNode(reader.Depth + 1);
                        XElement element = ReadElement(reader, budget);
                        if (parents.TryPeek(out XElement? parent)) parent.Add(element); else document.Add(element);
                        if (!reader.IsEmptyElement) parents.Push(element);
                        break;
                    case XmlNodeType.EndElement: parents.Pop(); break;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.SignificantWhitespace:
                        budget.InputNode(parents.Count);
                        if (parents.TryPeek(out XElement? textParent)) textParent.Add(new XText(reader.Value));
                        break;
                }
            }
        }
        catch (XmlException error)
        { throw FpxDiagnostics.FromReader("FPX XML无效或不是受支持的准备结构", reader, error); }
        catch (InvalidDataException error)
        { throw FpxDiagnostics.FromReader(error.Message, reader, error); }
        token.ThrowIfCancellationRequested();
        return document;
    }

    private static async Task<MemoryStream?> DecodeCompressionAsync(MemoryStream input, int maximum, CancellationToken token)
    {
        byte[] bytes = input.GetBuffer(); int length = checked((int)input.Length);
        if (length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return null;
        try { return await BoundedGzipPayload.DecompressAsync(bytes, length, maximum, token).ConfigureAwait(false); }
        catch (Exception error) when (error is InvalidDataException or IOException)
        { throw new InvalidDataException("FPX压缩正文损坏或解压超过字节限额，尚未开始XML解析。", error); }
    }

    private static XElement ReadElement(XmlReader reader, FpxReadBudget budget)
    {
        if (reader.NamespaceURI.Length != 0) throw new InvalidDataException("FPX对象元素暂不支持命名空间。");
        XElement element = new(reader.LocalName);
        if (reader is IXmlLineInfo location && location.HasLineInfo()) element.AddAnnotation(new FpxSourceLocation(location.LineNumber, location.LinePosition));
        while (reader.MoveToNextAttribute())
        {
            budget.InputNode(reader.Depth);
            if (reader.Prefix == "xmlns" || reader.Name == "xmlns")
            {
                if (reader.Value.Length != 0) throw new InvalidDataException("FPX不接受外部命名空间声明。");
                continue;
            }
            if (reader.NamespaceURI.Length != 0 && reader.NamespaceURI != XNamespace.Xml.NamespaceName)
                throw new InvalidDataException("FPX属性暂不支持自定义命名空间。");
            element.Add(new XAttribute(XName.Get(reader.LocalName, reader.NamespaceURI), reader.Value));
        }
        reader.MoveToElement();
        return element;
    }

    private static async Task<MemoryStream> CopyBoundedAsync(Stream source, int maximum, CancellationToken token)
    {
        MemoryStream output = new();
        try
        {
            byte[] buffer = new byte[81920]; int count;
            while ((count = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maximum - output.Length + 1)), token).ConfigureAwait(false)) != 0)
            {
                token.ThrowIfCancellationRequested();
                if (output.Length + count > maximum)
                {
                    InvalidDataException error = new("FPX输入字节超过限额，尚未开始XML解析。");
                    error.Data["FpxByteOffset"] = output.Length + count;
                    throw error;
                }
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            output.Position = 0; return output;
        }
        catch { output.Dispose(); throw; }
    }
}
