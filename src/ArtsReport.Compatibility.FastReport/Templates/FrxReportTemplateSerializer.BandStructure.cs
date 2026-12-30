using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>读取同表层级字段及空白补行。错误的目标不能回退成普通子带，否则每条真实记录后会额外输出一行。</summary>
    /// <param name="band">将保存内部毫米尺寸及字段路径的带。</param>
    /// <param name="element">源 FRX 的数据带或子带。</param>
    private static void ReadBandStructure(ReportBand band, XElement element)
    {
        if (band.Kind == ReportBandKind.GroupHeader)
        {
            band.GroupSortOrder = GetString(element, "SortOrder")?.Trim().ToUpperInvariant() switch
            {
                null or "ASCENDING" => ReportSortDirection.Ascending,
                "DESCENDING" => ReportSortDirection.Descending,
                "NONE" => ReportSortDirection.None,
                _ => throw new ReportTemplateSerializationException($"组头 {band.Name} 的 SortOrder 无法识别。"),
            };
        }
        if (band.Kind == ReportBandKind.Child && element.Attribute("CompleteToNRows") is not null)
            band.CompleteToNRows = GetNullableInt(element, "CompleteToNRows") ?? -1;
        if (band.Kind == ReportBandKind.Data)
        {
            band.IdColumn = NormalizeReference(GetString(element, "IdColumn"));
            band.ParentIdColumn = NormalizeReference(GetString(element, "ParentIdColumn"));
            if (element.Attribute("Indent") is not null)
                band.Indent = FromFastReportUnits(GetDouble(element, "Indent", double.NaN));
        }
        ValidateBandStructure(band);
    }

    /// <summary>按 FRX 的点单位写出缩进。保留带表名前缀的列名，避免误用主从表关系或表达式转换。</summary>
    /// <param name="band">待输出的内部带。</param>
    /// <param name="element">接收 FRX 属性的带节点。</param>
    private static void WriteBandStructure(ReportBand band, XElement element)
    {
        ValidateBandStructure(band);
        // FRX 省略 SortOrder 时默认升序。内部模型默认保持输入顺序，必须显式写出 None。
        if (band.Kind == ReportBandKind.GroupHeader)
            element.SetAttributeValue("SortOrder", band.GroupSortOrder.ToString());
        if (band.Kind == ReportBandKind.Child && band.CompleteToNRows > 0)
            element.SetAttributeValue("CompleteToNRows", band.CompleteToNRows);
        if (band.Kind != ReportBandKind.Data) return;
        AddAttribute(element, "IdColumn", band.IdColumn);
        AddAttribute(element, "ParentIdColumn", band.ParentIdColumn);
        if (band.Indent != 0 || !string.IsNullOrWhiteSpace(band.IdColumn))
            element.SetAttributeValue("Indent", FormatNumber(ToFastReportUnits(band.Indent)));
    }

    /// <summary>在读写两端拒绝无效的补行范围、残缺的层级定义与不可表示的缩进。</summary>
    /// <param name="band">当前模板中的带，错误时报告其名称。</param>
    private static void ValidateBandStructure(ReportBand band)
    {
        if (band.Kind == ReportBandKind.GroupHeader && !Enum.IsDefined(band.GroupSortOrder))
            throw new ReportTemplateSerializationException($"组头 {band.Name} 的排序方向无效。");
        if (band.Kind == ReportBandKind.Child)
        {
            if (band.CompleteToNRows is < 0 or > ReportBand.MaximumCompletionRows)
                throw new ReportTemplateSerializationException($"子带 {band.Name} 的 CompleteToNRows 必须在 0 至 {ReportBand.MaximumCompletionRows} 之间。");
            if (band.PrintIfDataBandEmpty && band.CompleteToNRows > 0)
                throw new ReportTemplateSerializationException($"子带 {band.Name} 不能同时指定仅空集显示和补足行数。");
        }
        if (band.Kind != ReportBandKind.Data) return;
        if (string.IsNullOrWhiteSpace(band.IdColumn) != string.IsNullOrWhiteSpace(band.ParentIdColumn))
            throw new ReportTemplateSerializationException($"数据带 {band.Name} 必须同时指定 IdColumn 和 ParentIdColumn。");
        if (band.Indent < 0 || !double.IsFinite(ToFastReportUnits(band.Indent)))
            throw new ReportTemplateSerializationException($"数据带 {band.Name} 的 Indent 必须是可表示的非负数。");
    }
}
