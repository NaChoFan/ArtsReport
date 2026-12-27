using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Layout.Maps;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>插入带有三块示意区域的离线地图，不向外部服务请求底图。</summary>
    internal void AddMap() => AddComponent(new MapObject
    {
        Name = CreateComponentName("Map"), Left = 5, Top = 1, Width = 85, Height = 48,
        GeoJson = """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"西区","Value":46},"geometry":{"type":"Polygon","coordinates":[[[112,33],[113,33.3],[113.4,32.6],[113.1,31.7],[112.2,32],[112,33]]]}},{"type":"Feature","properties":{"name":"北区","Value":82},"geometry":{"type":"Polygon","coordinates":[[[113,33.3],[114,33.7],[115,33.1],[114.6,32.5],[113.4,32.6],[113,33.3]]]}},{"type":"Feature","properties":{"name":"南区","Value":25},"geometry":{"type":"Polygon","coordinates":[[[113.4,32.6],[114.6,32.5],[115,31.8],[114,31.45],[113.1,31.7],[113.4,32.6]]]}}]}""",
    });

    /// <summary>仅在当前选中对象未发生变化时提交。异步读取期间切换模板或选中其他对象不会污染新选区。</summary>
    /// <param name="map">发起修改时选中的地图。</param>
    /// <param name="change">通过输入校验后提交的属性更新。</param>
    internal void EditMap(MapObject map, Action<MapObject> change)
    {
        if (IsBusy || SelectedComponent != map) return;
        CaptureEditSnapshot();
        change(map);
        MarkChanged();
    }

    /// <summary>解析并预检新的空间图层，验证成功后再替换旧图层。留空表示改用经纬度字段生成点。</summary>
    /// <param name="map">选中地图。</param>
    /// <param name="json">浏览器已读取的内嵌数据，不能是文件路径。</param>
    /// <returns>空串表示成功，其他值用于提示修正数据。</returns>
    internal string ReplaceMapLayer(MapObject map, string json)
    {
        if (IsBusy || SelectedComponent != map) return "选中的地图已改变。";
        if (json.Length > 0)
        {
            try
            {
                var candidate = new MapObject
                {
                    Width = 80, Height = 48, GeoJson = json, ValueField = map.ValueField,
                    SpatialColumn = map.SpatialColumn, LabelColumn = map.LabelColumn, Mercator = map.Mercator,
                };
                var layer = MapGeometry.Create(candidate, string.IsNullOrWhiteSpace(map.DataSourceName) ? null : new ReportDataTable());
                if (layer.Components.Count == 0) return "地图中没有可绘制的图形。";
            }
            catch (ReportLayoutException ex) { return ex.Message; }
        }
        EditMap(map, item => item.GeoJson = json);
        return "";
    }
}
