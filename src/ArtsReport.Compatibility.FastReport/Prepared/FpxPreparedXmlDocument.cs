using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>FPX结构读取结果；尚非可渲染的布局，不将其当作ReportDocument模板或完整PreparedPages实现。</summary>
public sealed class FpxPreparedXmlDocument
{
    internal FpxPreparedXmlDocument(XDocument source, IReadOnlyList<FpxPreparedXmlNode> pages)
    {
        SourceXml = source; Pages = pages; ReportInfo = FpxReportInfo.Read(source.Root!);
        ReportInfoFullyMapped = source.Root!.Attributes().All(attribute =>
            attribute.Name == "ArtsReport.SnapshotVersion" || FpxReportInfo.IsMappedAttribute(attribute.Name));
    }

    /// <summary>输入结构中的报告标题，不读取当前模板或执行表达式。</summary>
    public string Title => ReportInfo.Name;

    /// <summary>读取时冻结的已知报表信息；之后编辑SourceXml不隐式修改本快照。</summary>
    public FpxReportInfo ReportInfo { get; }

    /// <summary>根属性是否全部为已映射信息或已知快照标记；false时上层保存仍须拒绝未知信息丢失。</summary>
    public bool ReportInfoFullyMapped { get; }

    /// <summary>展开对象别名及属性差量后的准备页；每个运行节点独立，顺序与FPX相同。</summary>
    public IReadOnlyList<FpxPreparedXmlNode> Pages { get; }

    /// <summary>与页面共用读取预算的产品大纲分区。原生目录仍单独保存在源结构内。</summary>
    internal FpxPreparedXmlNode? OutlineSnapshot { get; init; }

    /// <summary>解析后的原生结构，保留源页、字典、资源和其他元数据；可由调用方编辑，不保证深度不可变或逐字节往返。</summary>
    public XDocument SourceXml { get; }
}

/// <summary>一个FPX运行对象的结构视图，不按文件中的名称反射或实例化CLR类型。</summary>
public sealed class FpxPreparedXmlNode
{
    internal FpxPreparedXmlNode(string typeName, IReadOnlyDictionary<XName, string> attributes, string text,
        IReadOnlyList<FpxPreparedXmlNode> children, XElement? prototype, XElement runtimeElement)
    { TypeName = typeName; Attributes = attributes; Text = text; Children = children; SourcePrototype = prototype; RuntimeElement = runtimeElement; }

    internal XElement RuntimeElement { get; }

    /// <summary>别名对应的源对象元素类型名，或无别名时的实际元素名；不表示该组件已经支持渲染。</summary>
    public string TypeName { get; }

    /// <summary>源属性与运行差量合并后的属性，运行值优先，显式空字符串也覆盖源值；名称区分大小写。</summary>
    public IReadOnlyDictionary<XName, string> Attributes { get; }

    /// <summary>该运行节点自身的直接文本/CDATA，不拼接其后代正文或计算方括号表达式。</summary>
    public string Text { get; }

    /// <summary>运行节点显式列出的子对象，不直接复制源页模板的带/组件，避免出现重复明细。</summary>
    public IReadOnlyList<FpxPreparedXmlNode> Children { get; }

    /// <summary>对应的原始源对象；复杂属性继承留给正式组件解码器，不能擅自把其全部模板子对象加入运行页。</summary>
    public XElement? SourcePrototype { get; }
}
