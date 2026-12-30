using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>把关系路径末端的字段别名还原为字典名。沿途表名和含空格的源名原样保留，歧义时不猜测。</summary>
    private static string? NormalizeChartField(XElement owner, string? expression)
    {
        string? result = NormalizeLocalExpression(owner, expression);
        if (result is not { Length: > 4 } || result[0] != '[' || result[^1] != ']' ||
            result.AsSpan(1, result.Length - 2).IndexOfAny('[', ']') >= 0 ||
            owner.Document?.Root?.Element("Dictionary") is not { } dictionary) return result;
        string field = result[1..^1];
        var tables = dictionary.Descendants().Where(node => node.Name.LocalName.EndsWith("DataSource", StringComparison.Ordinal)
            && node.Element("Column") is not null).Select(node => (Node: node, Name: GetString(node, "Name")))
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Name) && field.Contains("." + pair.Name + ".", StringComparison.Ordinal))
            .ToArray();
        var aliases = tables.SelectMany(table => table.Node.Elements("Column").Where(column =>
            GetString(column, "Alias") is { Length: > 0 } alias && field.EndsWith("." + table.Name + "." + alias, StringComparison.Ordinal)
            && !table.Node.Elements("Column").Any(other => GetString(other, "Name") == alias))).Take(2).ToArray();
        if (aliases.Length != 1 || GetString(aliases[0], "Name") is not { Length: > 0 } name) return result;
        string original = GetString(aliases[0], "Alias")!;
        return "[" + field[..^original.Length] + name + "]";
    }

    /// <summary>将原生绑定系列的方向、标签、调色板和折线轴转换成可编辑选项，保留明文配置优先级。</summary>
    private static void ReadBoundChartStyle(ChartObject chart, XElement source, ChartSeriesDefinition series, XElement? style)
    {
        if (style?.Parent?.Parent is not { } root) return;
        var settings = series.FrxOptions;
        string? type = GetString(style, "ChartType");
        if (source.Name == "SparklineObject" && type == "FastLine")
        {
            // FastLine 不绘制样式中遗留的普通折线标记。日期需沿时间轴定位，不能按非空月份等距分布。
            series.MarkerStyle = "None";
            series.Color ??= NormalizeColor(GetString(style, "Color"), "#418cf0");
            settings.TryAdd("FastLine", "true");
            settings.TryAdd("StrokeWidth", GetString(style, "BorderWidth") ?? "1");
            if (GetString(style, "XValueType") is "Date" or "DateTime") settings.TryAdd("TimeScale", "true");
            return;
        }
        if (type is not ("Bar" or "Doughnut") || GetString(style, "Label") is not { } label ||
            !label.Contains("#VALX", StringComparison.Ordinal) || !label.Contains("#VALY{C}", StringComparison.Ordinal)) return;
        if (source.Attribute("Title") is null)
            chart.Title = root.Element("Titles")?.Elements("Title").FirstOrDefault(item => GetBool(item, "Visible", true))?.Attribute("Text")?.Value ?? "";
        if (source.Attribute("ShowLegend") is null && source.Attribute("Legend.Visible") is null)
            chart.ShowLegend = root.Element("Legends")?.Element("Legend") is { } legend && GetBool(legend, "Enabled", true);
        settings.TryAdd("DataLabel", "CategoryCurrency");
        if (type == "Bar")
        {
            // MSChart 的 Bar 是横条，Column 才是竖柱。产品原生 ChartKind.Bar 仍由明文 ChartType 决定。
            if (source.Attribute("ChartType") is null)
            {
                chart.Kind = ChartKind.HorizontalBar;
                series.Kind = ChartKind.HorizontalBar;
            }
            series.Color ??= NormalizeColor(GetString(root, "PaletteCustomColors"), null);
            if (settings.TryGetValue("CollectedItemColor", out string? color) && NormalizeColor(color, null) is { } rgb)
                settings["CollectedItemColor"] = rgb;
            return;
        }
        if ((GetString(style, "Palette") ?? GetString(root, "Palette")) is "SeaGreen") settings.TryAdd("Palette", "SeaGreen");
        foreach (var token in (GetString(style, "CustomProperties") ?? "").Split(',', StringSplitOptions.TrimEntries))
        {
            string[] entry = token.Split('=', 2, StringSplitOptions.TrimEntries);
            if (entry.Length != 2) continue;
            if (entry[0] is "PieDrawingStyle" or "PieLabelStyle") settings.TryAdd(entry[0], entry[1]);
            if (entry[0] == "PieLineColor" && int.TryParse(entry[1], out int argb))
                settings.TryAdd("PieLineColor", $"#{argb & 0xffffff:x6}");
        }
    }

    /// <summary>原生图表把系列绘制样式另存为 Base64 XML。绑定业务字段的图表不读取示例 Points。</summary>
    /// <param name="chart">外层图表对象，明文系列属性优先。</param>
    /// <returns>原生绘制顺序的系列，缺失或并非受支持 XML 时沿用明文系列。</returns>
    private static XElement[] ReadChartStyles(XElement chart)
    {
        if ((string?)chart.Attribute("ChartData") is not { Length: > 0 and <= 4194304 } encoded) return [];
        try
        {
            using var input = new MemoryStream(Convert.FromBase64String(encoded), writable: false);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 3145728,
            });
            // 不加载原生图表组件，也不解析其中的 Image、URL 或事件。
            var root = XElement.Load(reader);
            return root.Name == "Chart" ? root.Element("Series")?.Elements("Series").ToArray() ?? [] : [];
        }
        catch (Exception error) when (error is XmlException or FormatException)
        {
            // 老版本 ChartData 允许二进制序列化。拒绝反序列化，只消费外部公开的明文元数据。
            return [];
        }
    }

    /// <summary>无数据绑定的静态图表保留可编辑的分类和多值点，不复制整个图表或可执行元数据。</summary>
    private static void ReadStaticChartSeries(ChartObject chart, XElement source, XElement[] series)
    {
        foreach (var item in series)
        {
            var points = item.Element("Points")?.Elements("DataPoint").Take(4097).ToArray();
            if (points is not { Length: > 0 and <= 4096 }) continue;
            var root = item.Parent?.Parent;
            string type = GetString(item, "ChartType") ?? "Column";
            var definition = new ChartSeriesDefinition
            {
                Name = GetString(item, "Name") ?? $"系列 {chart.Series.Count + 1}",
                Kind = MapChartKind(type),
            };
            var options = definition.FrxOptions;
            options["StaticChartType"] = type;
            options["StaticPoints"] = string.Join(";", points.Select((point, i) =>
                Uri.EscapeDataString(GetString(point, "AxisLabel") ?? GetString(point, "XValue") ?? $"{i + 1}") +
                    "=" + GetString(point, "YValues")));
            if (root?.Element("ChartAreas")?.Elements("ChartArea").Any(area =>
                area.Element("Area3DStyle") is { } style && GetBool(style, "Enable3D", false)) == true)
                options["StaticDepth"] = "true";
            if (GetString(item, "CustomProperties") is { Length: > 0 } properties)
                options["StaticStyle"] = properties;
            if (root?.Attribute("Palette") is { } palette) options["StaticPalette"] = palette.Value;
            chart.Series.Add(definition);
        }
        if (chart.Series.Count == 0) return;
        var metadata = series.First().Parent?.Parent;
        if (source.Attribute("Title") is null)
            chart.Title = metadata?.Element("Titles")?.Elements("Title")
                .FirstOrDefault(title => GetBool(title, "Visible", true))?.Attribute("Text")?.Value ?? "";
        var legend = metadata?.Element("Legends")?.Elements("Legend").FirstOrDefault();
        if (source.Attribute("ShowLegend") is null && source.Attribute("Legend.Visible") is null)
            chart.ShowLegend = legend is not null && GetBool(legend, "Enabled", true);
        if (legend is not null && source.Attribute("Legend.Position") is null && source.Attribute("LegendPosition") is null)
            chart.LegendPosition = MapLegendPosition(GetString(legend, "Docking"));
    }
}
