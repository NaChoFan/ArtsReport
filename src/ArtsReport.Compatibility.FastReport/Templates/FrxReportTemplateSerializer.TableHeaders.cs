using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Serialization;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>强制分页不可因拼写错误静默关闭，保留节点和属性位置供宿主定位。</summary>
    private static bool ReadTablePageBreak(XElement node)
    {
        if (node.Attribute("PageBreak") is not { } attribute) return false;
        if (bool.TryParse(attribute.Value, out bool enabled)) return enabled;
        IXmlLineInfo location = attribute;
        string axis = node.Name.LocalName == "TableColumn" ? "COLUMN" : "ROW";
        throw new ReportTemplateSerializationException($"FRX_TABLE_{axis}_PAGE_BREAK_INVALID：{node.Name.LocalName}[{node.Attribute("Name")?.Value}]/@PageBreak（第{location.LineNumber}行，第{location.LinePosition}列），行列前换页必须为true或false。");
    }

    /// <summary>行列保留数量共用严格整数入口，避免小数截断或错误回退，错误仍定位到具体节点与属性。</summary>
    private static int ReadTableKeepCount(XElement node, string name)
    {
        if (node.Attribute(name) is not { } attribute) return 0;
        if (int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count >= 0) return count;
        IXmlLineInfo location = attribute;
        string axis = name == "KeepColumns" ? "COLUMNS" : "ROWS";
        throw new ReportTemplateSerializationException($"FRX_TABLE_KEEP_{axis}_INVALID：{node.Name.LocalName}[{node.Attribute("Name")?.Value}]/@{name}（第{location.LineNumber}行，第{location.LinePosition}列），连续保留行列数必须为非负整数。");
    }

    /// <summary>无FixedRows保持旧产品单行意图；显式声明严格解析，不用浮点截断或非法回退伪造表头。</summary>
    private static int? ReadTableHeaderRowCount(XElement table)
    {
        if (table.Attribute("FixedRows") is not { } attribute)
            return GetBool(table, "ArtsReport.LegacyHeaderRow", false) || table.Attribute("FixedColumns") is null ? null : 0;
        if (int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count >= 0) return count;
        IXmlLineInfo location = attribute;
        throw new ReportTemplateSerializationException($"FRX_TABLE_HEADER_ROWS_INVALID：TableObject[{table.Attribute("Name")?.Value}]/@FixedRows（第{location.LineNumber}行，第{location.LinePosition}列），固定表头行数必须为非负整数。");
    }

    private static int ReadTableHeaderColumnCount(XElement table)
    {
        if (table.Attribute("FixedColumns") is not { } attribute) return 0;
        if (int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) && count >= 0) return count;
        throw InvalidTablePaginationAttribute(table, attribute, "FRX_TABLE_HEADER_COLUMNS_INVALID");
    }

    private static ReportTablePageOrder ReadTablePageOrder(XElement table)
    {
        if (table.Attribute("Layout") is not { } attribute) return ReportTablePageOrder.AcrossThenDown;
        if (Enum.TryParse(attribute.Value, true, out ReportTablePageOrder order) && Enum.IsDefined(order)) return order;
        throw InvalidTablePaginationAttribute(table, attribute, "FRX_TABLE_PAGE_ORDER_INVALID");
    }

    private static ReportTemplateSerializationException InvalidTablePaginationAttribute(XElement table, XAttribute attribute, string code)
    {
        IXmlLineInfo location = attribute;
        return new($"{code}：TableObject[{table.Attribute("Name")?.Value}]/@{attribute.Name.LocalName}（第{location.LineNumber}行，第{location.LinePosition}列），固定列数必须为非负整数，Layout必须为有效分页枚举。");
    }
}
