using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>按字典所有权检查子节点；第三方 Provider 属性已保留，但未知子元素没有无损容器。</summary>
    private static void AuditDictionary(XElement parent, ReportLoadOptions options)
    {
        foreach (XElement child in parent.Elements())
        {
            string name = child.Name.LocalName;
            string owner = parent.Name.LocalName;
            bool source = name.EndsWith("DataSource", StringComparison.Ordinal);
            bool column = name is "Column" or "CalculatedColumn";
            bool recognized = owner == "Dictionary"
                ? IsConnectionElement(child) || source || name is "Parameter" or "Relation" or "Total"
                : IsConnectionElement(parent) ? source
                : owner.EndsWith("DataSource", StringComparison.Ordinal) ? column || source || name is "CommandParameter" or "ProcedureParameter" or "Parameter"
                : owner is "Column" or "CalculatedColumn" ? column
                : owner == "Parameter" && name == "Parameter";
            if (!recognized)
            {
                ReportUnsupported(child, options, "FRX_DICTIONARY_CONTENT_UNSUPPORTED", "未支持该字典子元素的完整语义和往返结构，请保留原始模板。");
                continue;
            }
            if (source && name is not ("TableDataSource" or "BusinessObjectDataSource"))
                ReportUnsupported(child, options, "FRX_DATASOURCE_FALLBACK", "该数据源类型只导入通用字段，原 Provider 数据访问语义与节点类型不能完整恢复。");
            // 原生业务对象子集合依赖隐式父行，不等价于两个顶层源；不能误报严格导入无损。
            // 产品自身写出的平面源及显式Relation不经过此分支，既有对象图模板不受影响。
            if (name == "BusinessObjectDataSource" && child.Ancestors().Any(element => element.Name.LocalName == "BusinessObjectDataSource"))
                ReportUnsupported(child, options, "FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED", "原生嵌套业务对象的隐式父子绑定及层级表达式尚未完整映射；当前仅展开通用字段，不能保证明细隔离或无损写回。请保留原始模板，或使用已验证的显式对象图模板。");
            AuditDictionary(child, options);
        }
    }

    /// <summary>只在真实映射分派未识别时报告，避免维护另一份易漂移的组件白名单。</summary>
    private static ReportComponent? SkipUnsupportedComponent(XElement element, ReportLoadOptions options)
    {
        ReportUnsupported(element, options, "FRX_ELEMENT_SKIPPED", "未支持该元素，元素及其子内容未进入报表模型；重新保存不能保留这些内容。");
        return null;
    }

    private static void ReportUnsupported(XElement element, ReportLoadOptions options, string code, string message)
    {
        string path = string.Join("/", element.AncestorsAndSelf().Reverse().Select(item =>
            item.Name.LocalName + (item.Attribute("Name") is XAttribute name ? $"[{name.Value}]" : string.Empty)));
        IXmlLineInfo location = element;
        ReportImportDiagnostic diagnostic = new(code, message, path, location.LineNumber, location.LinePosition);
        options.Diagnostics.Add(diagnostic);
        if (options.RejectUnsupportedContent)
            throw new ReportTemplateSerializationException($"{code}：{path}（第 {diagnostic.Line} 行，第 {diagnostic.Column} 列）。{message}");
    }
}
