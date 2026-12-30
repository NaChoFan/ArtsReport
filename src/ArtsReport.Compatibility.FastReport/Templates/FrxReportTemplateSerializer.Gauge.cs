using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>保存量程、数据表达式和可编辑的指针、刻度与标签。自定义角度另以扩展字段保存。</summary>
    private static XElement CreateGaugeElement(GaugeObject gauge, string? dataSource)
    {
        string tag = gauge.Kind switch
        {
            GaugeKind.Simple => "SimpleGauge", GaugeKind.Linear => "LinearGauge", GaugeKind.Radial => "RadialGauge",
            GaugeKind.Progress => "SimpleProgressGauge",
            _ => throw new InvalidOperationException("未知仪表类型。"),
        };
        XElement element = new(tag, new XAttribute("Minimum", gauge.Minimum), new XAttribute("Maximum", gauge.Maximum),
            new XAttribute("Value", gauge.Value), new XAttribute("ArtsReport.AccentColor", gauge.AccentColor),
            new XAttribute("ArtsReport.DetailedScale", gauge.DetailedScale),
            new XAttribute("ArtsReport.SweepAngle", gauge.SweepAngle), new XAttribute("ArtsReport.Rotation", gauge.Rotation));
        if (gauge.BorderLines == ReportBorderLines.None) element.Add(new XAttribute("Border.Lines", "None"));
        if (gauge.Kind == GaugeKind.Radial)
        {
            AddAttribute(element, "Type", gauge.SweepAngle switch { 180 => "Semicircle", 90 => "QuarterCircle", _ => "Circle" });
            AddAttribute(element, "Position", gauge.Rotation switch { 90 => "Right", 180 => "Bottom", 270 => "Left", _ => "Top" });
        }
        if (gauge.SmallPointer) AddAttribute(element, "Pointer.Type", "Small");
        AddAttribute(element, "Pointer.Fill.Color", gauge.AccentColor);
        AddAttribute(element, "Pointer.BorderColor", gauge.PointerBorderColor ?? "Transparent");
        AddAttribute(element, "Scale.MajorTicks.Color", gauge.MajorTickColor);
        AddAttribute(element, "Scale.MinorTicks.Color", gauge.MinorTickColor);
        element.Add(new XAttribute("Scale.MajorTicks.Width", gauge.MajorTickWidth),
            new XAttribute("Scale.MinorTicks.Width", gauge.MinorTickWidth),
            new XAttribute("ArtsReport.MajorDivisions", gauge.MajorDivisions),
            new XAttribute("ArtsReport.MinorDivisions", gauge.MinorDivisions));
        if (gauge.MajorDivisions > 0) element.Add(new XAttribute("Scale.MajorTicks.Count", gauge.MajorDivisions + 1));
        if (gauge.MinorDivisions > 0) element.Add(new XAttribute("Scale.MinorTicks.Count", gauge.MinorDivisions - 1));
        Dimension("Scale.MajorTicks.Length", gauge.MajorTickLength);
        Dimension("Scale.MinorTicks.Length", gauge.MinorTickLength);
        Dimension("Pointer.Width", gauge.PointerWidth);
        Dimension("Pointer.Height", gauge.PointerHeight);
        if (gauge.FontFamily is { Length: > 0 } family && gauge.FontSize is double size)
            AddAttribute(element, "Scale.Font", $"{family}, {FormatNumber(size)}pt");
        if (gauge.LabelFontFamily is { Length: > 0 } labelFamily)
            AddAttribute(element, "Label.Font", $"{labelFamily}, {FormatNumber(gauge.LabelFontSize)}pt");
        element.Add(new XAttribute("ArtsReport.LabelFontSize", gauge.LabelFontSize));
        AddAttribute(element, "Label.Text", gauge.LabelText);
        if (!string.IsNullOrWhiteSpace(gauge.Expression))
            AddAttribute(element, "Expression", string.IsNullOrWhiteSpace(dataSource) ? gauge.Expression :
                ToFrxCalculatedExpression(gauge.Expression, dataSource));
        return element;

        // 刻度长度与指针尺寸按原生仪表双倍绘图坐标保存，线宽仍是设计像素。
        void Dimension(string name, double mm)
        {
            if (mm > 0) element.Add(new XAttribute(name, ToFastReportUnits(mm) * 2));
        }
    }

    /// <summary>读取各类仪表的缺省几何、图元样式和刻度。百分比进度与双侧量尺使用独立语义。</summary>
    private static GaugeObject MapGauge(XElement element)
    {
        var gauge = new GaugeObject
        {
            Kind = element.Name.LocalName switch
            {
                "LinearGauge" => GaugeKind.Linear, "SimpleGauge" => GaugeKind.Simple, "SimpleProgressGauge" => GaugeKind.Progress, _ => GaugeKind.Radial,
            },
            Minimum = GetDouble(element, "Minimum", 0), Maximum = GetDouble(element, "Maximum", 100),
            Value = GetDouble(element, "Value", 0),
            Expression = NormalizeExpression(GetString(element, "Expression"), element),
            AccentColor = GetString(element, "ArtsReport.AccentColor") ?? NormalizeColor(GetString(element, "Pointer.Fill.Color"), null) ?? "#176B9F",
            DetailedScale = GetBool(element, "ArtsReport.DetailedScale", element.Name == "SimpleProgressGauge" ||
                element.Attribute("Width") is null || element.Attribute("Height") is null || element.Attribute("Type") is not null ||
                element.Attributes().Any(a => a.Name.LocalName.StartsWith("Scale.", StringComparison.Ordinal) ||
                    a.Name.LocalName.StartsWith("Pointer.", StringComparison.Ordinal) || a.Name.LocalName.StartsWith("Label.", StringComparison.Ordinal))),
            SweepAngle = GetDouble(element, "ArtsReport.SweepAngle", GetString(element, "Type") switch
            {
                "Semicircle" => 180, "QuarterCircle" or "Quarter" => 90, _ => 270,
            }),
            Rotation = GetDouble(element, "ArtsReport.Rotation", GetString(element, "Position") switch
            {
                "Right" => 90, "Bottom" => 180, "Left" => 270, _ => 0,
            }),
            SmallPointer = GetString(element, "Pointer.Type") == "Small",
            PointerBorderColor = NormalizeColor(GetString(element, "Pointer.BorderColor"), null),
            MajorTickColor = NormalizeColor(GetString(element, "Scale.MajorTicks.Color"), null) ?? "#515151",
            MinorTickColor = NormalizeColor(GetString(element, "Scale.MinorTicks.Color"), null) ?? "#858585",
            MajorTickWidth = GetDouble(element, "Scale.MajorTicks.Width", 2),
            MinorTickWidth = GetDouble(element, "Scale.MinorTicks.Width", 1),
            MajorDivisions = (int)GetDouble(element, "ArtsReport.MajorDivisions", Math.Max(0, GetDouble(element, "Scale.MajorTicks.Count", 1) - 1)),
            MinorDivisions = (int)GetDouble(element, "ArtsReport.MinorDivisions", GetDouble(element, "Scale.MinorTicks.Count", -1) + 1),
            MajorTickLength = Dimension("Scale.MajorTicks.Length"), MinorTickLength = Dimension("Scale.MinorTicks.Length"),
            PointerWidth = Dimension("Pointer.Width"), PointerHeight = Dimension("Pointer.Height"),
            LabelText = GetString(element, "Label.Text"),
        };
        bool radial = gauge.Kind == GaugeKind.Radial;
        ApplyCommonProperties(gauge, element, "GaugeObject", radial ? 151.2 : 302.4, radial ? 151.2 : 75.6);
        if (GetString(element, "Scale.Font") is { Length: > 0 } scale)
        {
            gauge.FontFamily = scale.Split(',')[0].Trim();
            gauge.FontSize = ParseFontSize(scale, 9);
        }
        if (GetString(element, "Label.Font") is { Length: > 0 } label)
        {
            gauge.LabelFontFamily = label.Split(',')[0].Trim();
            gauge.LabelFontSize = ParseFontSize(label, 9);
        }
        gauge.LabelFontSize = GetDouble(element, "ArtsReport.LabelFontSize", gauge.LabelFontSize);
        if (gauge.DetailedScale && element.Attribute("Border.Lines") is null) gauge.BorderLines = ReportBorderLines.All;
        if (string.Equals(GetString(element, "Border.Color"), "Transparent", StringComparison.OrdinalIgnoreCase))
            gauge.BorderLines = ReportBorderLines.None;
        return gauge;

        double Dimension(string name) => FromFastReportUnits(GetDouble(element, name, 0) / 2);
    }
}
