using System.Xml;
using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>保存流式构造节点的输入位置，不依赖LINQ XML内部私有注解类型。</summary>
internal sealed record FpxSourceLocation(int Line, int Column);

/// <summary>统一FPX错误上下文；消息只显示有限对象标识，完整标识/位置保留在异常Data供宿主安全诊断。</summary>
internal static class FpxDiagnostics
{
    /// <summary>为恢复阶段的运行节点创建带对象/原输入行列的错误，保留可选原始原因，不回显整个正文。</summary>
    /// <param name="reason">宿主控制的错误说明，不应包含原始业务正文。</param>
    /// <param name="node">已读取的运行节点，位置来自实际输入而非重新生成的XML。</param>
    /// <param name="cause">原始解析/限额/转换异常。</param>
    /// <returns>带FPX结构化上下文的格式异常。</returns>
    internal static InvalidDataException At(string reason, FpxPreparedXmlNode node, Exception? cause = null)
    { ArgumentNullException.ThrowIfNull(reason); ArgumentNullException.ThrowIfNull(node); return At(reason, node.RuntimeElement, cause); }

    internal static InvalidDataException At(string reason, XElement element, Exception? cause = null)
    {
        FpxSourceLocation? location = element.Annotation<FpxSourceLocation>();
        InvalidDataException error = Create(reason, (string?)element.Attribute("Name") ?? element.Name.LocalName, location?.Line ?? 0, location?.Column ?? 0, cause);
        if (element.Attribute("name") is XAttribute reference) error.Data["FpxReferenceName"] = reference.Value;
        return error;
    }

    internal static InvalidDataException FromReader(string reason, XmlReader reader, Exception cause)
    {
        IXmlLineInfo? location = reader as IXmlLineInfo;
        int line = cause is XmlException xml ? xml.LineNumber : location?.LineNumber ?? 0;
        int column = cause is XmlException xmlError ? xmlError.LinePosition : location?.LinePosition ?? 0;
        return Create(reason, reader.LocalName, line, column, cause);
    }

    private static InvalidDataException Create(string reason, string name, int line, int column, Exception? cause = null)
    {
        string display = name.Length > 80 ? name[..80] + "…" : name;
        InvalidDataException error = new($"{reason}（对象{display}，第{line}行，第{column}列）。", cause);
        error.Data["FpxObjectName"] = name; error.Data["FpxLineNumber"] = line; error.Data["FpxLinePosition"] = column;
        return error;
    }
}
