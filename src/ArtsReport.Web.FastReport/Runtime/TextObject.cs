using System.Xml.Linq;
using System.Drawing;

namespace FastReport;

/// <summary>旧宿主在 Prepare 前调整字体使用的 FRX 文本视图。</summary>
public sealed class TextObject
{
    private readonly XElement _element;
    /// <summary>包装当前模板内的文本节点，不共享其他请求的 XML。</summary>
    internal TextObject(XElement element) => _element = element;

    /// <summary>模板原始文字或表达式。</summary>
    public string Text => (string?)_element.Attribute("Text") ?? "";

    /// <summary>读取字体描述。旧宿主传入的 Drawing.Font 在兼容边界转换为描述，不传递 GDI 句柄。</summary>
    public FontDescription Font
    {
        get => new((string?)_element.Attribute("Font") ?? "Arial, 10pt");
        set => _element.SetAttributeValue("Font", value.ToString());
    }
}
