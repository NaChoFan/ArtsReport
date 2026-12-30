using System.Text.Json.Serialization;

namespace ArtsReport.Core;

/// <summary>离线专题地图。按空间属性与报表数据分组关联，或直接从表的经纬度列生成点图。不会读取外部文件。</summary>
public sealed class MapObject : ReportComponent
{
    /// <summary>内嵌地理数据，使用 WGS84 经度、纬度顺序。为空时从已登记的数据源读取坐标。</summary>
    public string GeoJson { get; set; } = string.Empty;

    /// <summary>已登记的分析数据表名称。为空时显示内嵌图形的原始值。</summary>
    public string? DataSourceName { get; set; }

    /// <summary>图形属性中用于关联数据行的列名。</summary>
    public string SpatialColumn { get; set; } = "name";

    /// <summary>图形属性中作为标签的列名，空值回退到空间关联键。</summary>
    public string LabelColumn { get; set; } = "name";

    /// <summary>分析表中与空间键匹配的字段，点图使用此字段显示标签。</summary>
    public string KeyField { get; set; } = "Name";

    /// <summary>分析值列，不绑定表时从图形属性读取该列。</summary>
    public string ValueField { get; set; } = "Value";

    /// <summary>从表直接生成点时使用的经度字段，单位为度。</summary>
    public string LongitudeField { get; set; } = "Longitude";

    /// <summary>从表直接生成点时使用的纬度字段，单位为度。</summary>
    public string LatitudeField { get; set; } = "Latitude";

    /// <summary>多个数据行对应同一区域时使用的分析函数。</summary>
    public ReportTotalKind Aggregate { get; set; }

    /// <summary>是否使用 Web Mercator 投影。关闭时在经纬度坐标系等比缩放。</summary>
    public bool Mercator { get; set; } = true;

    /// <summary>是否在图形中心或点位下方显示名称。</summary>
    public bool ShowLabels { get; set; } = true;

    /// <summary>是否在标签内显示分析值，最多保留两位小数。</summary>
    public bool ShowValues { get; set; } = true;

    /// <summary>是否显示分析数据的渐变图例和取值范围。</summary>
    public bool ShowLegend { get; set; } = true;

    /// <summary>分析值最小时的颜色，格式为六位十六进制 RGB。</summary>
    public string LowColor { get; set; } = "#D6EAF8";

    /// <summary>分析值最大时的颜色，格式为六位十六进制 RGB。</summary>
    public string HighColor { get; set; } = "#125989";

    /// <summary>按图层边界等比缩放并以左上角定位，关闭时沿用居中留白模式。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FitLayer { get; set; }

    /// <summary>获取或设置图层相对左边界的偏移，单位为毫米。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double MapOffsetX { get; set; }

    /// <summary>获取或设置图层相对上边界的偏移，单位为毫米。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double MapOffsetY { get; set; }

    /// <summary>无分析列时使用的分区调色板，Pastel 表示循环使用柔和的分类颜色。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegionPalette { get; set; }

    /// <summary>区域间的分隔线颜色，与外侧地图边框分开设置。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegionBorderColor { get; set; }

    /// <summary>分析色阶的中点颜色，未设置时使用起止色的线性插值。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RangeMiddleColor { get; set; }

    /// <summary>等距分级数量，零表示连续色阶。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RangeCount { get; set; }

    /// <summary>区域数值显示格式。C 表示当地货币并按两位小数显示。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MapLabelFormat { get; set; }
}
