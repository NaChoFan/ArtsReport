using System.Globalization;
using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Layout.Maps;

/// <summary>读取有限大小的内嵌 GeoJSON 或现有数据表，既不发网络请求，也不更改外层数据带的当前行。</summary>
internal sealed class MapDataReader(MapObject map, ReportDataTable? table, CancellationToken token)
{
    private const int MaxFeatures = 5000;
    private const int MaxPoints = 120000;
    private readonly List<MapFeature> _features = [];
    private int _points;
    private int _sourceIndex = -1;
    private string _spatialKey = "";

    /// <summary>按图层来源读取图形。拒绝丢失的坐标、未知形状和超限数据，避免无提示的错误地图。</summary>
    /// <returns>投影后的点线面和关联的分析结果。</returns>
    internal IReadOnlyList<MapFeature> Read()
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(map.GeoJson))
        {
            if (table is null) throw new ReportLayoutException("地图需要内嵌 GeoJSON 或包含经纬度的数据源。");
            if (string.IsNullOrWhiteSpace(map.LongitudeField) || string.IsNullOrWhiteSpace(map.LatitudeField))
                throw new ReportLayoutException("请指定地图的经度与纬度字段。");
            foreach (var row in table.Rows)
            {
                _sourceIndex++;
                token.ThrowIfCancellationRequested();
                double x = Number(row.Get(map.LongitudeField)) ?? throw new ReportLayoutException("缺少地图经度字段。");
                double y = Number(row.Get(map.LatitudeField)) ?? throw new ReportLayoutException("缺少地图纬度字段。");
                string title = string.IsNullOrEmpty(map.KeyField) ? "" : Text(row.Get(map.KeyField));
                _spatialKey = title;
                double? value = string.IsNullOrEmpty(map.ValueField) ? null : Number(row.Get(map.ValueField));
                Add(ShapeKind.Ellipse, title, value, [Project(x, y)]);
            }
            return _features;
        }

        if (map.GeoJson.Length > 8 * 1024 * 1024) throw new ReportLayoutException("地图 GeoJSON 不得超过 8 Mi 字符。");
        var values = Aggregate();
        try
        {
            using var doc = JsonDocument.Parse(map.GeoJson, new JsonDocumentOptions { MaxDepth = 32 });
            var root = doc.RootElement;
            string? type = root.GetProperty("type").GetString();
            if (type == "FeatureCollection")
            {
                foreach (var feature in root.GetProperty("features").EnumerateArray()) ReadFeature(feature, values);
            }
            else if (type == "Feature") ReadFeature(root, values);
            else ReadGeometry(root, "", null);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ReportLayoutException("无法读取 GeoJSON，请核对 type、features 和经纬度坐标。", ex);
        }
        return _features;
    }

    /// <summary>一次遍历读取分组字段并按分析函数归并，空数值不作为零值计入平均数。</summary>
    /// <returns>按空间键查找的聚合表，键不区分大小写。</returns>
    private Dictionary<string, double?> Aggregate()
    {
        Dictionary<string, double?> output = new(StringComparer.OrdinalIgnoreCase);
        if (table is null) return output;
        if (string.IsNullOrWhiteSpace(map.KeyField) || (map.Aggregate != ReportTotalKind.Count && string.IsNullOrWhiteSpace(map.ValueField)))
            throw new ReportLayoutException("区域地图需要关联字段，数值统计还需要指定数值字段。");
        Dictionary<string, List<double>> groups = new(StringComparer.OrdinalIgnoreCase);
        foreach (var row in table.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (!row.TryGet(map.KeyField, out var key)) throw new ReportLayoutException($"地图数据源缺少关联字段 {map.KeyField}。");
            string name = Text(key);
            if (name.Length == 0) continue;
            if (!groups.TryGetValue(name, out var bucket)) groups.Add(name, bucket = []);
            if (map.Aggregate == ReportTotalKind.Count) bucket.Add(1);
            else if (!row.TryGet(map.ValueField, out var field)) throw new ReportLayoutException($"地图数据源缺少数值字段 {map.ValueField}。");
            else if (Number(field) is { } number) bucket.Add(number);
        }
        foreach (var (key, values) in groups)
        {
            token.ThrowIfCancellationRequested();
            if (values.Count == 0) continue;
            double total = map.Aggregate switch
            {
                ReportTotalKind.Sum => values.Sum(),
                ReportTotalKind.Min => values.Min(),
                ReportTotalKind.Max => values.Max(),
                ReportTotalKind.Avg => values.Average(),
                ReportTotalKind.Count => values.Count,
                ReportTotalKind.CountDistinct => values.Distinct().Count(),
                _ => throw new ReportLayoutException("未知的地图聚合类型。"),
            };
            if (!double.IsFinite(total)) throw new ReportLayoutException("地图分析数据溢出。");
            output.Add(key, total);
        }
        return output;
    }

    /// <summary>先匹配业务键。绑定外部表后不再使用图形自带的旧数值填补未匹配的地区。</summary>
    /// <param name="feature">当前 GeoJSON 特征。</param>
    /// <param name="values">报表数据聚合结果。</param>
    private void ReadFeature(JsonElement feature, Dictionary<string, double?> values)
    {
        token.ThrowIfCancellationRequested();
        if (feature.GetProperty("type").GetString() != "Feature") throw new ReportLayoutException("地图集合只能包含 Feature。");
        feature.TryGetProperty("properties", out var properties);
        string key = Property(properties, map.SpatialColumn);
        if (key.Length == 0 && feature.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number) key = Text(id.ToString());
        string label = Property(properties, map.LabelColumn);
        _spatialKey = key;
        double? value = table is null ? Number(Property(properties, map.ValueField)) : values.GetValueOrDefault(key);
        var geometry = feature.GetProperty("geometry");
        if (geometry.ValueKind != JsonValueKind.Null) ReadGeometry(geometry, label.Length == 0 ? key : label, value);
    }

    /// <summary>读取简单属性值，忽略多层对象和数组，保留中文字段。</summary>
    private static string Property(JsonElement attributes, string name)
    {
        if (attributes.ValueKind != JsonValueKind.Object) return "";
        foreach (var item in attributes.EnumerateObject())
            if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)
                && item.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number) return Text(item.Value.ToString());
        return "";
    }

    /// <summary>展开点、线、面及多部件对象。多部件的分析值不重复聚合。</summary>
    private void ReadGeometry(JsonElement geometry, string label, double? value)
    {
        _sourceIndex++;
        string? kind = geometry.GetProperty("type").GetString();
        var coordinates = geometry.GetProperty("coordinates");
        if (kind is "MultiPoint" or "MultiLineString" or "MultiPolygon")
        {
            if (coordinates.GetArrayLength() == 0) throw new ReportLayoutException("多部件地图几何缺少坐标。");
            foreach (var item in coordinates.EnumerateArray()) ReadPart(kind[5..], item, label, value);
        }
        else ReadPart(kind, coordinates, label, value);
    }

    /// <summary>解析单个图形并验证最小顶点数。内环通过反向绕行保留孔洞。</summary>
    private void ReadPart(string? kind, JsonElement coordinates, string label, double? value)
    {
        switch (kind)
        {
            case "Point": Add(ShapeKind.Ellipse, label, value, [Point(coordinates)]); break;
            case "LineString": Add(ShapeKind.Polyline, label, value, Line(coordinates, false)); break;
            case "Polygon":
                List<(double X, double Y)> path = [];
                double outer = 0;
                foreach (var item in coordinates.EnumerateArray())
                {
                    var ring = Line(item, true);
                    double area = 0;
                    for (int i = 1; i < ring.Count; i++) area += ring[i - 1].X * ring[i].Y - ring[i].X * ring[i - 1].Y;
                    if (area == 0) throw new ReportLayoutException("地图多边形投影后面积为零。");
                    if (path.Count == 0) outer = area;
                    else if (Math.Sign(area) == Math.Sign(outer)) ring.Reverse();
                    path.AddRange(ring);
                    if (ring.Count != path.Count) path.Add(path[0]);
                    if (path.Count > 4096) throw new ReportLayoutException("地图单个区域超过 4096 个顶点，请先简化。");
                }
                if (path.Count == 0) throw new ReportLayoutException("地图多边形没有外环。");
                Add(ShapeKind.Polygon, label, value, path);
                break;
            default: throw new ReportLayoutException($"暂不支持地图几何类型 {kind}。");
        }
    }

    /// <summary>逐点读取路径，闭环必须由同一坐标开始和结束。</summary>
    private List<(double X, double Y)> Line(JsonElement coordinates, bool ring)
    {
        int length = coordinates.GetArrayLength();
        if (length < (ring ? 4 : 2) || length > 4096) throw new ReportLayoutException("地图路径的顶点数无效或超过 4096。");
        var points = coordinates.EnumerateArray().Select(Point).ToList();
        if (ring && points[0] != points[^1]) throw new ReportLayoutException("地图多边形轮廓没有闭合。");
        return points;
    }

    /// <summary>读取坐标对，忽略可选海拔，不将单个标量解释为坐标。</summary>
    private (double X, double Y) Point(JsonElement item)
    {
        if (item.GetArrayLength() < 2) throw new ReportLayoutException("每个地图位置需要经度和纬度。");
        return Project(item[0].GetDouble(), item[1].GetDouble());
    }

    /// <summary>检查 WGS84 输入，墨卡托纬度限定在常用网络地图的投影有效区间。</summary>
    private (double X, double Y) Project(double x, double y)
    {
        token.ThrowIfCancellationRequested();
        if (++_points > MaxPoints) throw new ReportLayoutException("地图总顶点数超过 12 万。");
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 180 || Math.Abs(y) > 90)
            throw new ReportLayoutException("经度须在 −180 到 180 度之间，纬度须在 −90 到 90 度之间。");
        return (x, map.Mercator ? Math.Asinh(Math.Tan(Math.Clamp(y, -85.05112878, 85.05112878) * Math.PI / 180)) * 180 / Math.PI : y);
    }

    /// <summary>行数和多部件拆分后的图形数共享上限。</summary>
    private void Add(ShapeKind kind, string label, double? value, List<(double X, double Y)> points)
    {
        if (_features.Count >= MaxFeatures) throw new ReportLayoutException("地图超过 5000 个图形，请筛选后再展示。");
        _features.Add(new(kind, label, value, points, _sourceIndex, _spatialKey));
    }

    /// <summary>键值按固定文化读取，限制标签长度，避免生成超长文本。</summary>
    private static string Text(object? item)
    {
        string text = Convert.ToString(item, CultureInfo.InvariantCulture)?.Trim() ?? "";
        return text.Length <= 256 ? text : throw new ReportLayoutException("地图标签或键超过 256 个字符。");
    }

    /// <summary>空值不参与着色。拒绝非数和无穷大。</summary>
    private static double? Number(object? item)
    {
        string text = Text(item);
        if (text.Length == 0) return null;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)) return value;
        throw new ReportLayoutException("地图的数据列必须是有限数值。");
    }
}
