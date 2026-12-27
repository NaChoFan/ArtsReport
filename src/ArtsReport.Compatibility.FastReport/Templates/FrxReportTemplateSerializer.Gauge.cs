using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>保存仪表基础量程和行表达式，自定义主色用产品扩展属性保存。</summary>
    private static XElement CreateGaugeElement(GaugeObject gauge, string? dataSource)
    {
        string tag = gauge.Kind switch
        {
            GaugeKind.Simple => "SimpleGauge", GaugeKind.Linear => "LinearGauge", GaugeKind.Radial => "RadialGauge",
            _ => throw new InvalidOperationException("未知仪表类型。"),
        };
        XElement element = new(tag, new XAttribute("Minimum", gauge.Minimum), new XAttribute("Maximum", gauge.Maximum),
            new XAttribute("Value", gauge.Value), new XAttribute("ArtsReport.AccentColor", gauge.AccentColor));
        if (!string.IsNullOrWhiteSpace(gauge.Expression))
            AddAttribute(element, "Expression", string.IsNullOrWhiteSpace(dataSource) ? gauge.Expression :
                ToFrxCalculatedExpression(gauge.Expression, dataSource));
        return element;
    }

    /// <summary>将主流仪表节点读取为可编辑的量程、指针及读数，原生复杂刻度样式不映射。</summary>
    private static GaugeObject MapGauge(XElement element)
    {
        var gauge = new GaugeObject
        {
            Kind = element.Name.LocalName switch
            {
                "LinearGauge" => GaugeKind.Linear, "SimpleGauge" => GaugeKind.Simple, _ => GaugeKind.Radial,
            },
            Minimum = GetDouble(element, "Minimum", 0), Maximum = GetDouble(element, "Maximum", 100),
            Value = GetDouble(element, "Value", 0),
            Expression = NormalizeExpression(GetString(element, "Expression"), element),
            AccentColor = GetString(element, "ArtsReport.AccentColor") ?? "#176B9F",
        };
        ApplyCommonProperties(gauge, element, "GaugeObject", 189, 113.4);
        return gauge;
    }
}
