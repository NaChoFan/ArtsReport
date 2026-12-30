using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>只接受同带中唯一引用、无事件、初始按名称升序的标题按钮。</summary>
    /// <param name="button">原生排序按钮。</param>
    /// <returns>可以映射为同带矩阵的独立排序命令时为真。</returns>
    private static bool IsAdvancedSortButton(XElement button) => !button.HasElements && GetString(button, "Name") is { Length: > 0 } name
        && GetString(button, "Sort") == "Ascending"
        && button.Attributes().All(attribute => attribute.Name.LocalName is "Name" or "Left" or "Top" or "Width" or "Height"
            or "Border.Color" or "SymbolSize" or "Sort" or "AllowInactiveSort" or "InactiveSortColor")
        && button.Parent?.Elements("AdvMatrixObject").Count(item => (string?)item.Element("Rows")?.Element("Descriptor")?.Attribute("SortToggledBy") == name) == 1;

    /// <summary>独立按钮转换为可编辑的单格标题，保留位置、名称和高宽。排序命令由对应的矩阵选项在预览时绑定。</summary>
    /// <param name="button">通过反向关联检查的原始按钮。</param>
    /// <returns>一行一列的静态按钮原型。</returns>
    private static TableObject MapAdvancedSortButton(XElement button)
    {
        TableObject table = new() { HeaderRowCount = 0 };
        ApplyCommonProperties(table, button, "MatrixSortButton", 18.9, 28.35);
        table.Columns.Add(new() { Width = table.Width });
        table.Rows.Add(new() { Height = table.Height, Cells = [new TableCell
        {
            Text = "↑", HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center,
            BorderLines = ReportBorderLines.None, Foreground = "#FFFFFF",
        }] });
        return table;
    }

    /// <summary>只读取内嵌图表类型，拒绝外部实体、超长载荷、多系列、非折线或任意事件。示例数据点不作为业务数据。</summary>
    /// <param name="graph">用于值列表的迷你图控件。</param>
    /// <returns>确认是无外部引用的单系列线图时为真。</returns>
    private static bool HasLineTrend(XElement graph)
    {
        if (GetString(graph, "ChartData") is not { Length: > 0 and <= 131072 } data) return false;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(data));
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = 131072 });
            var chart = XDocument.Load(reader);
            var series = chart.Root?.Element("Series")?.Elements("Series").ToArray();
            return chart.Root?.Name == "Chart" && series is [var line] && GetString(line, "ChartType") is "FastLine" or "Line"
                && !chart.Descendants().Attributes().Any(attribute => attribute.Name.LocalName.EndsWith("Event", StringComparison.Ordinal));
        }
        catch (Exception error) when (error is XmlException or FormatException) { return false; }
    }
}
