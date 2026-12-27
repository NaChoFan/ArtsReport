using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>还原原生子集合的真实注册路径；显示Alias不参与业务属性绑定，显式ReferenceName优先保留。</summary>
    private static string? GetBusinessObjectReferenceName(XElement source)
    {
        string? explicitReference = GetString(source, "ReferenceName");
        if (!string.IsNullOrWhiteSpace(explicitReference)) return explicitReference;
        if (source.Name.LocalName != "BusinessObjectDataSource") return explicitReference;
        XElement? ancestor = source.Ancestors().FirstOrDefault(element => element.Name.LocalName == "BusinessObjectDataSource");
        if (ancestor is null) return explicitReference;

        string? parentReference = GetBusinessObjectReferenceName(ancestor) ?? GetString(ancestor, "Name");
        if (string.IsNullOrWhiteSpace(parentReference)) return null;
        // Column可包装复杂属性，集合仍属于实际父行。这里只保留类型路径，不生成关系或伪造包装行。
        var members = source.AncestorsAndSelf().TakeWhile(element => !ReferenceEquals(element, ancestor)).Reverse();
        List<string> segments = [parentReference];
        foreach (XElement member in members)
        {
            string? property = GetString(member, "PropName");
            if (string.IsNullOrWhiteSpace(property)) property = GetString(member, "Name");
            if (string.IsNullOrWhiteSpace(property)) return null;
            segments.Add(property);
        }
        return string.Join('.', segments);
    }
}
