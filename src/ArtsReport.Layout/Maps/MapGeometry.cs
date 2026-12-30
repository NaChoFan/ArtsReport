using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout.Maps;

/// <summary>把专题地图投影成既有的折线、多边形、点和静态标签，供编辑画布、分页、准备文件与导出共享。</summary>
public static class MapGeometry
{
    private static readonly string[] Pastel = ["#BFE089", "#C8BDB7", "#FFFA9C", "#F4C58A", "#87CEE2", "#E6A096", "#A0A0DC", "#FF9595"];

    /// <summary>从已授权的表和内嵌地理数据生成相对坐标容器。缺失数据以浅灰色表示。</summary>
    /// <param name="map">地图模型，不修改其字段或数据源。</param>
    /// <param name="table">分析数据表。设计预览可传空，仅预览内嵌地物。</param>
    /// <param name="token">协作取消标记。</param>
    /// <returns>图层及图例所在的容器。</returns>
    public static ContainerObject Create(MapObject map, ReportDataTable? table = null, CancellationToken token = default)
        => CreateLayer(map, table, token, null);

    /// <summary>布局明细图时，同时记录图形名称对应的冻结数据。绘图或导出不需要反查地理信息。</summary>
    internal static ContainerObject CreateLayer(MapObject map, ReportDataTable? table, CancellationToken token,
        Dictionary<string, (string Key, string Label)>? bindings)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!double.IsFinite(map.Width) || !double.IsFinite(map.Height) || map.Width <= 0 || map.Height <= 0)
            throw new ReportLayoutException("地图宽度和高度必须为正的有限数值。");
        int low = Parse(map.LowColor), high = Parse(map.HighColor);
        int? middle = map.RangeMiddleColor is { Length: > 0 } midpoint ? Parse(midpoint) : null;
        if (map.RangeCount is < 0 or > 64 || !double.IsFinite(map.MapOffsetX) || !double.IsFinite(map.MapOffsetY))
            throw new ReportLayoutException("地图分级数需为 0 至 64，偏移量必须是有限数值。");
        if (map.RegionBorderColor is { Length: > 0 } stroke) Parse(stroke);
        var features = new MapDataReader(map, table, token).Read();
        var box = new ContainerObject { Name = map.Name, Top = map.Top, Left = map.Left, Width = map.Width, Height = map.Height };
        if (features.Count == 0) return box;
        var points = features.SelectMany(f => f.Points).ToList();
        double west = points.Min(p => p.X), east = points.Max(p => p.X), south = points.Min(p => p.Y), north = points.Max(p => p.Y);
        var values = features.Where(f => f.Value.HasValue).Select(f => f.Value!.Value).ToArray();
        double min = values.Length == 0 ? 0 : values.Min(), max = values.Length == 0 ? 0 : values.Max();
        if (!double.IsFinite(max - min)) throw new ReportLayoutException("地图的数值范围过大。");
        bool legend = map.ShowLegend && values.Length != 0 && map.Height >= 18 && map.Width >= 30;
        double area = map.Height - (legend && !map.FitLayer ? 7 : 0);
        double font = map.FontSize is > 0 and <= 96 ? map.FontSize.Value : Math.Clamp(area * .24, 5, 10);
        double scale = Math.Min(map.Width * (map.FitLayer ? 1 : .85) / Math.Max(1e-8, east - west),
            area * (map.FitLayer ? 1 : .78) / Math.Max(1e-8, north - south));
        double originX = map.MapOffsetX + (map.FitLayer ? 0 : (map.Width - (east - west) * scale) / 2);
        double originY = map.MapOffsetY + (map.FitLayer ? 0 : (area - (north - south) * scale) / 2);
        // 一个地物可由众多岛屿组成，只有主要区域显示一份标注。相同名称的不同地物仍然独立。
        var mainRegions = features.Where(f => f.Kind == ShapeKind.Polygon).GroupBy(f => f.SourceIndex)
            .ToDictionary(group => group.Key, group => group.MaxBy(f => PolygonArea(f.Points)));
        List<TextObject> labels = [];
        foreach (var feature in features.OrderBy(f => f.Kind == ShapeKind.Polygon ? 0 : f.Kind == ShapeKind.Polyline ? 1 : 2))
        {
            token.ThrowIfCancellationRequested();
            var vertices = feature.Points.Select(p => (X: originX + (p.X - west) * scale,
                Y: originY + (north - p.Y) * scale)).ToList();
            double left = vertices.Min(p => p.X), top = vertices.Min(p => p.Y);
            double width = vertices.Max(p => p.X) - left, height = vertices.Max(p => p.Y) - top;
            double x = left + width / 2, y = top + height / 2;
            double ratio = feature.Value is double n && max > min ? (n - min) / (max - min) : .5;
            string color = feature.Value.HasValue ? RangeColor(low, middle, high, ratio, map.RangeCount)
                : string.Equals(map.RegionPalette, "Pastel", StringComparison.OrdinalIgnoreCase) ? Pastel[feature.SourceIndex % Pastel.Length]
                : map.RangeCount > 0 ? map.LowColor : "#DDE4E9";
            var shape = new ShapeObject
            {
                Name = map.Name + "_Feature" + box.Components.Count,
                Kind = feature.Kind, FillColor = feature.Kind == ShapeKind.Polyline ? null : color,
                StrokeColor = feature.Kind == ShapeKind.Polyline ? feature.Value.HasValue ? color : map.HighColor
                    : map.RegionBorderColor ?? (map.FitLayer ? "#A9A9A9" : "#587080"),
                StrokeWidth = feature.Kind == ShapeKind.Polyline ? 1.2 : map.FitLayer ? .75 : .5,
            };
            if (feature.Kind == ShapeKind.Ellipse)
            {
                double radius = Math.Min(2.6, Math.Min(area, map.Width) * .055) * (.55 + ratio * .45);
                shape.Left = x - radius; shape.Top = y - radius;
                shape.Width = shape.Height = 2 * radius;
                y += radius + 2;
            }
            else
            {
                shape.Left = left; shape.Top = top;
                shape.Width = Math.Max(.001, width); shape.Height = Math.Max(.001, height);
                shape.Points = vertices.Select(p => new ShapePoint
                {
                    X = Math.Clamp((p.X - left) / shape.Width * 100, 0, 100),
                    Y = Math.Clamp((p.Y - top) / shape.Height * 100, 0, 100),
                }).ToList();
            }
            box.Components.Add(shape);
            if (bindings is not null && feature.SpatialKey.Length != 0) bindings[shape.Name] = (feature.SpatialKey, feature.Label);
            if (feature.Kind == ShapeKind.Polygon && !ReferenceEquals(mainRegions[feature.SourceIndex], feature)) continue;
            string label = map.ShowLabels ? feature.Label : "";
            if (map.FitLayer && feature.Kind == ShapeKind.Polygon)
            {
                if (height < font * .4 || width < TextLayoutLineBreaker.MeasureLongestLine(label, font) * .88) continue;
                if (map.ShowValues && feature.Value is double amount)
                    label = (label + "\n" + (map.MapLabelFormat is "C" or "c" ? amount.ToString("C2", CultureInfo.CurrentCulture) : Format(amount))).Trim();
                if (label.Length == 0) continue;
                var tag = RegionLabel(map, map.Name + "_Label" + labels.Count, label, x, y, font);
                if (bindings is not null && feature.SpatialKey.Length != 0) bindings[tag.Name] = (feature.SpatialKey, feature.Label);
                labels.Add(tag);
                continue;
            }
            if (map.ShowValues && feature.Value is double value) label = (label + " " + Format(value)).Trim();
            if (label.Length > 0)
            {
                if (feature.Kind == ShapeKind.Polygon) (x, y) = Inside(vertices, x, y, height);
                double size = Math.Min(map.Width, Math.Max(14, label.Length * font * .38 + 2));
                var tag = Label(map.Name + "_Label" + labels.Count, label, Math.Clamp(x - size / 2, 0, map.Width - size),
                    Math.Clamp(y - 2.25, 0, Math.Max(0, area - 4.5)), size, font);
                int rgb = Parse(color);
                if (bindings is not null && feature.SpatialKey.Length != 0) bindings[tag.Name] = (feature.SpatialKey, feature.Label);
                if (feature.Kind == ShapeKind.Polygon &&
                    ((rgb >> 16) * 299 + ((rgb >> 8) & 255) * 587 + (rgb & 255) * 114) < 133000) tag.Foreground = "#FFFFFF";
                labels.Add(tag);
            }
        }
        box.Components.AddRange(labels);
        if (legend && map.RangeCount > 0 && min < max) AddRanges(box, map, min, max, low, middle, high);
        else if (legend) AddLegend(box, min, max, low, high);
        return box;
    }

    /// <summary>用环的有向面积之和选择最大分区，避免按顶点数选中细碎的岛屿。</summary>
    private static double PolygonArea(List<(double X, double Y)> points)
    {
        double sum = 0;
        for (int i = 1; i < points.Count; i++)
            sum += points[i - 1].X * points[i].Y - points[i].X * points[i - 1].Y;
        return Math.Abs(sum);
    }

    /// <summary>将数值分入等距色阶。区间边界使用与图例相同的分级颜色。</summary>
    private static string RangeColor(int low, int? middle, int high, double position, int count)
    {
        if (count > 1) position = Math.Min(count - 1, Math.Floor(position * count)) / (count - 1);
        if (count == 1) position = .5;
        if (middle is not int center) return Blend(low, high, position);
        return position <= .5 ? Blend(low, center, position * 2) : Blend(center, high, position * 2 - 1);
    }

    /// <summary>按区域中心放置地名和数值。标注为常量文本，不能触发表达式求值。</summary>
    private static TextObject RegionLabel(MapObject map, string name, string caption, double x, double y, double size)
    {
        double width = Math.Min(map.Width, Math.Max(10, TextLayoutLineBreaker.MeasureLongestLine(caption, size) * 1.3 + 3));
        double height = Math.Min(map.Height, size * (caption.Contains('\n') ? 1.05 : .56));
        return new TextObject
        {
            Name = name, Text = caption, AllowExpressions = false, Foreground = "#000000",
            FontFamily = map.FontFamily, FontSize = size, WordWrap = false,
            Left = Math.Clamp(x - width / 2, 0, map.Width - width), Top = Math.Clamp(y - height / 2, 0, map.Height - height),
            Width = width, Height = height, HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center,
        };
    }

    /// <summary>左下角绘制分级图例，交错显示各区间的上下界。</summary>
    private static void AddRanges(ContainerObject box, MapObject map, double min, double max, int low, int? middle, int high)
    {
        int count = map.RangeCount;
        double step = Math.Min(10, box.Width / (count + 2));
        double top = box.Height - 16;
        box.Components.Add(new ShapeObject
        {
            Name = box.Name + "_Legend", Kind = ShapeKind.Rectangle, Width = (count + 2) * step, Height = 16,
            Left = 0, Top = top, StrokeColor = "#C0C0C0", StrokeWidth = .75, FillColor = "#FFFFFF",
        });
        for (int i = 0; i <= count; i++)
        {
            double x = (i + 1) * step;
            if (i < count) box.Components.Add(new ShapeObject
            {
                Name = box.Name + "_Key" + i, Kind = ShapeKind.Rectangle, Left = x, Top = top + 6.5,
                Width = step, Height = 4, StrokeColor = "#AAAAAA", StrokeWidth = .65,
                FillColor = RangeColor(low, middle, high, (i + .5) / count, count),
            });
            string text = (min + (max - min) * i / count).ToString("0", CultureInfo.InvariantCulture);
            box.Components.Add(RegionLabel(map, box.Name + "_Level" + i, text, x, top + (i % 2 == 0 ? 13.5 : 3.5), 9));
        }
    }

    /// <summary>若包围盒中心落在凹口或孔洞内，沿水平扫描线找出图形内部较宽的一段作为标注位置。</summary>
    private static (double X, double Y) Inside(List<(double X, double Y)> vertices, double x, double y, double height)
    {
        List<double> intersections = [];
        (double X, double Y) position = (x, y);
        double best = 0;
        for (int scan = 0; scan <= 8; scan++)
        {
            double offset = ((scan + 1) / 2) * .1 * (scan % 2 == 0 ? 1 : -1);
            double line = y + offset * height;
            intersections.Clear();
            for (int i = 1; i < vertices.Count; i++)
            {
                var a = vertices[i - 1];
                var b = vertices[i];
                if ((a.Y > line) == (b.Y > line)) continue;
                intersections.Add(a.X + (line - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            }
            intersections.Sort();
            for (int i = 1; i < intersections.Count; i += 2)
            {
                double start = intersections[i - 1], end = intersections[i];
                if (scan == 0 && x > start && x < end) return (x, y);
                double score = (end - start) * (1 - Math.Abs(offset));
                if (score <= best) continue;
                best = score;
                position = ((start + end) / 2, line);
            }
        }
        return position;
    }

    /// <summary>只从有效范围生成图例。所有值相等时单独给出图例色块和唯一值。</summary>
    private static void AddLegend(ContainerObject box, double min, double max, int low, int high)
    {
        int count = min < max ? 12 : 1;
        double step = box.Width * .48 / count;
        for (int i = 0; i < count; i++)
        {
            string color = Blend(low, high, count == 1 ? .5 : i / (count - 1d));
            box.Components.Add(new ShapeObject
            {
                Name = box.Name + "_Key" + i, Kind = ShapeKind.Rectangle, Left = box.Width * .26 + i * step,
                Top = box.Height - 5, Width = step, Height = 3, StrokeWidth = .12, StrokeColor = color, FillColor = color,
            });
        }
        box.Components.Add(Label(box.Name + "_Minimum", Format(min), 0, box.Height - 6, box.Width * .25, 8));
        if (max > min) box.Components.Add(Label(box.Name + "_Maximum", Format(max), box.Width * .75, box.Height - 6, box.Width * .25, 8));
    }

    /// <summary>生成不会被再次解释为模板表达式的标签。</summary>
    private static TextObject Label(string name, string caption, double x, double y, double width, double size) => new()
    {
        Name = name, Text = caption, Left = x, Top = y, Width = width, Height = 4.5, FontSize = size,
        Foreground = "#143148", AllowExpressions = false, Bold = true, HorizontalAlignment = TextHorizontalAlignment.Center,
    };

    /// <summary>以固定小数点和最多两位小数显示分析值。</summary>
    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>限制颜色为标准 RGB，拒绝动态样式内容。</summary>
    private static int Parse(string? color) => color is { Length: 7 } && color[0] == '#' &&
        int.TryParse(color.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
        ? rgb : throw new ReportLayoutException("地图颜色需要 #RRGGBB 格式。");

    /// <summary>逐通道插值，避免相邻颜色通道进位。</summary>
    private static string Blend(int low, int high, double ratio)
    {
        int rgb = 0;
        for (int shift = 0; shift <= 16; shift += 8)
        {
            int a = (low >> shift) & 255, b = (high >> shift) & 255;
            rgb |= (int)Math.Round(a + (b - a) * ratio) << shift;
        }
        return "#" + rgb.ToString("X6", CultureInfo.InvariantCulture);
    }
}
