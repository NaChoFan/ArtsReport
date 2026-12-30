using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>将 FRX 页面分栏直接读为毫米。页面坐标和数据带的像素分栏使用不同单位。</summary>
    /// <param name="settings">已经读取纸张宽度和边距的页面设置。</param>
    /// <param name="element">包含 Columns.Count、Columns.Width 和可选栏起点的 ReportPage 节点。</param>
    private static void ReadPageColumns(PageSettings settings, XElement element)
    {
        if (element.Attribute("Columns.Count") is not null)
            settings.ColumnCount = GetNullableInt(element, "Columns.Count") ?? 0;
        if (element.Attribute("Columns.Width") is not null)
            settings.ColumnWidth = GetDouble(element, "Columns.Width", double.NaN);
        if (!PageSettings.TryParseColumnPositions(GetString(element, "Columns.Positions"), out var positions))
            throw new ReportTemplateSerializationException("Columns.Positions 必须是用逗号分隔的毫米坐标。");
        settings.ColumnPositions = positions;
        if (settings.GetColumnError() is { } error) throw new ReportTemplateSerializationException(error);
    }

    /// <summary>输出页面级栏数、栏宽和显式起点。保留自动栏宽及自动排列，修改纸宽后仍可重新均分。</summary>
    /// <param name="settings">当前页面的分栏设置。</param>
    /// <param name="element">即将写出的 ReportPage 节点。</param>
    private static void WritePageColumns(PageSettings settings, XElement element)
    {
        if (settings.GetColumnError() is { } error) throw new ReportTemplateSerializationException(error);
        if (settings.ColumnCount > 1) element.SetAttributeValue("Columns.Count", settings.ColumnCount);
        if (settings.ColumnWidth > 0) element.SetAttributeValue("Columns.Width", FormatNumber(settings.ColumnWidth));
        if (settings.ColumnPositions.Count > 0)
            element.SetAttributeValue("Columns.Positions", string.Join(",", settings.ColumnPositions.Select(value => FormatNumber(value))));
    }
}
