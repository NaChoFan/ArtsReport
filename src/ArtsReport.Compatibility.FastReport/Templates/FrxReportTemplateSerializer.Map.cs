using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>点图写入简单字段引用，内嵌 GeoJSON、显示设置使用带产品前缀的扩展属性。</summary>
    /// <param name="map">原地图模型。</param>
    /// <returns>供通用组件外观写入器补充的地图元素。</returns>
    private static XElement CreateMapElement(MapObject map)
    {
        var layer = new XElement("MapLayer", new XAttribute("Name", map.Name + "_Layer"),
            new XAttribute("SpatialSource", string.IsNullOrWhiteSpace(map.GeoJson) ? "ApplicationData" : "ShpFile"),
            new XAttribute("LabelColumn", map.LabelColumn), new XAttribute("SpatialColumn", map.SpatialColumn),
            new XAttribute("Function", map.Aggregate), new XAttribute("ArtsReport.KeyField", map.KeyField),
            new XAttribute("ArtsReport.ValueField", map.ValueField), new XAttribute("ArtsReport.Longitude", map.LongitudeField),
            new XAttribute("ArtsReport.Latitude", map.LatitudeField), new XAttribute("ArtsReport.ShowLabels", map.ShowLabels),
            new XAttribute("ArtsReport.ShowValues", map.ShowValues), new XAttribute("ArtsReport.LowColor", map.LowColor),
            new XAttribute("ArtsReport.HighColor", map.HighColor));
        AddAttribute(layer, "ArtsReport.GeoJson", map.GeoJson);
        AddAttribute(layer, "Palette", map.RegionPalette);
        AddAttribute(layer, "DefaultShapeStyle.BorderColor", map.RegionBorderColor);
        AddAttribute(layer, "ColorRanges.MiddleColor", map.RangeMiddleColor);
        AddAttribute(layer, "LabelFormat", map.MapLabelFormat);
        if (map.RangeCount > 0) layer.SetAttributeValue("ArtsReport.RangeCount", map.RangeCount);
        if (map.FitLayer) layer.SetAttributeValue("ArtsReport.FitLayer", true);
        AddAttribute(layer, "DataSource", map.DataSourceName);
        if (!string.IsNullOrWhiteSpace(map.DataSourceName))
        {
            layer.SetAttributeValue("AnalyticalValue", $"[{map.DataSourceName}.{map.ValueField}]");
            if (string.IsNullOrWhiteSpace(map.GeoJson))
            {
                layer.SetAttributeValue("LabelValue", $"[{map.DataSourceName}.{map.KeyField}]");
                layer.SetAttributeValue("LongitudeValue", $"[{map.DataSourceName}.{map.LongitudeField}]");
                layer.SetAttributeValue("LatitudeValue", $"[{map.DataSourceName}.{map.LatitudeField}]");
            }
            else layer.SetAttributeValue("SpatialValue", $"[{map.DataSourceName}.{map.KeyField}]");
        }
        var element = new XElement("MapObject", new XAttribute("MercatorProjection", map.Mercator),
            new XAttribute("ArtsReport.ShowLegend", map.ShowLegend), layer);
        if (map.MapOffsetX != 0) element.SetAttributeValue("OffsetX", FormatNumber(ToFastReportUnits(map.MapOffsetX)));
        if (map.MapOffsetY != 0) element.SetAttributeValue("OffsetY", FormatNumber(ToFastReportUnits(map.MapOffsetY)));
        return element;
    }

    /// <summary>仅接受明确支持的图层。路径、远端地址和未识别的原生二进制不会自动读取或按普通点解释。</summary>
    /// <param name="element">原始 FRX 地图节点。</param>
    /// <param name="options">控制诊断及严格加载的选项。</param>
    /// <returns>可编辑地图或明确诊断后的空结果。</returns>
    private static MapObject? ReadMapObject(XElement element, ReportLoadOptions options)
    {
        var layers = element.Elements().Where(e => e.Name.LocalName == "MapLayer").ToArray();
        if (layers.Length != 1)
        {
            ReportUnsupported(element, options, "FRX_MAP_LAYER_COUNT", "仅支持单个 MapLayer，请先拆分图层。");
            return null;
        }
        var layer = layers[0];
        string json = GetString(layer, "ArtsReport.GeoJson") ?? "";
        string? source = GetString(layer, "DataSource");
        bool pointMode = string.IsNullOrWhiteSpace(json);
        if (!string.IsNullOrWhiteSpace(GetString(layer, "Shapefile")) || layer.HasElements ||
            !string.IsNullOrWhiteSpace(GetString(layer, "Filter")) || !string.IsNullOrWhiteSpace(GetString(layer, "ZoomPolygon")) ||
            !string.IsNullOrEmpty(GetString(layer, "Shapes")) ||
            pointMode && (GetString(layer, "SpatialSource") != "ApplicationData" || string.IsNullOrWhiteSpace(source)))
        {
            ReportUnsupported(layer, options, "FRX_MAP_LAYER_SOURCE", "不读取外部文件、原生二进制或过滤图层。请显式导入 SHP/DBF 或内嵌 GeoJSON。");
            return null;
        }
        string? key = ReadMapField(layer, "ArtsReport.KeyField", pointMode ? "LabelValue" : "SpatialValue", source, "Name");
        string? value = ReadMapField(layer, "ArtsReport.ValueField", "AnalyticalValue", source, "Value");
        string? latitude = ReadMapField(layer, "ArtsReport.Latitude", "LatitudeValue", source, "Latitude");
        string? longitude = ReadMapField(layer, "ArtsReport.Longitude", "LongitudeValue", source, "Longitude");
        string function = GetString(layer, "Function") ?? "Sum";
        if (function == "Average") function = "Avg";
        if (key is null || value is null || latitude is null || longitude is null ||
            !Enum.TryParse<ReportTotalKind>(function, true, out var aggregate) || !Enum.IsDefined(aggregate))
        {
            ReportUnsupported(layer, options, "FRX_MAP_EXPRESSION", "地图仅支持同一数据表的简单字段及已知聚合方法。");
            return null;
        }
        var result = new MapObject
        {
            GeoJson = json, DataSourceName = source, Aggregate = aggregate,
            SpatialColumn = GetString(layer, "SpatialColumn") ?? "name", LabelColumn = GetString(layer, "LabelColumn") ?? "name",
            KeyField = key, ValueField = value, LatitudeField = latitude, LongitudeField = longitude,
            ShowLabels = GetBool(layer, "ArtsReport.ShowLabels", true), ShowValues = GetBool(layer, "ArtsReport.ShowValues", true),
            ShowLegend = GetBool(element, "ArtsReport.ShowLegend", true), Mercator = GetBool(element, "MercatorProjection", true),
            LowColor = GetString(layer, "ArtsReport.LowColor") ?? NormalizeColor(GetString(layer, "ColorRanges.StartColor"), null) ?? "#D6EAF8",
            HighColor = GetString(layer, "ArtsReport.HighColor") ?? NormalizeColor(GetString(layer, "ColorRanges.EndColor"), null) ?? "#125989",
            FitLayer = GetBool(layer, "ArtsReport.FitLayer", GetString(layer, "BoxAsString") is { Length: > 0 }),
            MapOffsetX = FromFastReportUnits(GetDouble(element, "OffsetX", 0)),
            MapOffsetY = FromFastReportUnits(GetDouble(element, "OffsetY", 0)),
            RegionPalette = GetString(layer, "Palette"),
            RegionBorderColor = NormalizeColor(GetString(layer, "DefaultShapeStyle.BorderColor"), null),
            RangeMiddleColor = NormalizeColor(GetString(layer, "ColorRanges.MiddleColor"), null),
            RangeCount = (int)GetDouble(layer, "ArtsReport.RangeCount",
                GetString(layer, "ColorRanges.RangesAsString")?.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length ?? 0),
            MapLabelFormat = GetString(layer, "LabelFormat"),
        };
        ApplyCommonProperties(result, element, "MapObject", 378, 226.8);
        if (GetString(layer, "DefaultShapeStyle.Font") is { Length: > 0 } font)
        {
            result.FontFamily = font.Split(',')[0].Trim();
            result.FontSize = ParseFontSize(font, 9);
        }
        result.IsVisible &= GetBool(layer, "Visible", true);
        MapScriptEvents(element, result);
        return result;
    }

    /// <summary>剥离同一来源的方括号字段前缀，拒绝公式和跨源引用。扩展字段按静态键使用。</summary>
    private static string? ReadMapField(XElement layer, string extension, string native, string? source, string fallback)
    {
        if (GetString(layer, extension) is { } key) return key;
        if (GetString(layer, native) is not { Length: > 0 } raw) return fallback;
        string field = raw.StartsWith('[') && raw.EndsWith(']') ? raw[1..^1] : raw;
        if (!string.IsNullOrEmpty(source) && field.StartsWith(source + ".", StringComparison.OrdinalIgnoreCase)) field = field[(source.Length + 1)..];
        return field.Length > 0 && field.All(c => char.IsLetterOrDigit(c) || c is '_' or ' ') ? field : null;
    }
}
