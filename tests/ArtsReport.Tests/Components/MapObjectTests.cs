using System.Net;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Layout.Maps;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Navigation;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>验证专题地图从模板、数据分组、设计编辑到冻结导出的完整链路。</summary>
public sealed class MapObjectTests
{
    private static readonly string Sample = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "regions.frx");

    /// <summary>一组岛屿使用同一个填色和单份主岛标签，第二个地物使用独立颜色和标注。</summary>
    /// <returns>通过模板服务读取合成地理数据并核对投影位置。</returns>
    [Fact]
    public async Task MultipartRegionsShareOnePaletteSlotAndLabel()
    {
        var map = await ReadRegionMapAsync(false);
        var container = MapGeometry.Create(map);
        var areas = container.Components.OfType<ShapeObject>().Where(shape => shape.Kind == ShapeKind.Polygon).ToArray();
        Assert.Equal(new[] { "#BFE089", "#BFE089", "#C8BDB7" }, areas.Select(shape => shape.FillColor));
        Assert.Equal(0, areas[0].Left, 5);
        Assert.Equal(10, areas[0].Top, 5);
        Assert.Equal(100, areas[2].Left + areas[2].Width, 5);
        var labels = container.Components.OfType<TextObject>().ToArray();
        Assert.Equal(new[] { "West", "East" }, labels.Select(label => label.Text));
        Assert.Equal(20, labels[0].Left + labels[0].Width / 2, 5);
    }

    /// <summary>图形与标签都携带同一受控空间键，预览不公开原始参数，离线输出不携带交互命令。</summary>
    /// <returns>基于同一次布局生成交互预览与静态快照。</returns>
    [Fact]
    public async Task MapDetailCommandsBindToSpatialKeysInPreviewOnly()
    {
        const string xml = """
            <Report><Dictionary><Parameter Name="Region" DataType="System.String"/></Dictionary>
              <ReportPage Name="P"><ReportTitleBand Name="Title" Height="320">
                <MapObject Name="Areas" Width="300" Height="300" Hyperlink.Kind="DetailPage" Hyperlink.DetailPageName="Details" Hyperlink.ReportParameter="Region">
                  <MapLayer Name="Layer" LabelColumn="label" SpatialColumn="key"
                    ArtsReport.GeoJson='{"type":"Feature","properties":{"key":"opaque-zone-55","label":"North"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,1],[0,0]]]}}'/>
                </MapObject>
              </ReportTitleBand></ReportPage>
              <ReportPage Name="Details" Visible="false"/>
            </Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        int registrations = 0;
        var interaction = new HtmlPreviewInteraction
        {
            DetailCommand = (_, component) =>
            {
                if (component.MapRegionLabel is null) return null;
                Assert.Equal("opaque-zone-55", component.HyperlinkValue);
                Assert.Equal("North", component.MapRegionLabel);
                Assert.Equal("Region", component.DetailParameterName);
                return "token" + ++registrations;
            },
        };
        var renderer = new HtmlReportRenderer();
        var preview = await renderer.RenderAsync(new() { LayoutDocument = layout, Purpose = RenderPurpose.Preview, FormatOptions = interaction });
        var html = Encoding.UTF8.GetString(preview.Content);
        Assert.Equal(2, registrations);
        Assert.Contains("report-map-layer", html);
        Assert.Contains("data-ar-detail=\"token2\"", html);
        Assert.DoesNotContain("opaque-zone-55", html);
        var snapshot = Encoding.UTF8.GetString((await renderer.RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.DoesNotContain("report-map-layer", snapshot);
        Assert.DoesNotContain("data-ar-detail", snapshot);
    }

    /// <summary>从原生独立图层读取等距分级，验证中点、边界颜色、货币标签和分级图例。</summary>
    /// <returns>由 FRX 读取并排版的地图回归。</returns>
    [Fact]
    public async Task ClassedLayersUseColorStopsAndExplicitLabelFormat()
    {
        var map = await ReadRegionMapAsync(true);
        Assert.Equal(3, map.RangeCount);
        var container = MapGeometry.Create(map);
        var colors = container.Components.OfType<ShapeObject>().Where(shape => shape.Name.StartsWith("Map1_Key", StringComparison.Ordinal));
        Assert.Equal(new[] { "#ADD8E6", "#F0E68C", "#E9967A" }, colors.Select(shape => shape.FillColor));
        var areas = container.Components.OfType<ShapeObject>().Where(shape => shape.Kind == ShapeKind.Polygon).ToArray();
        Assert.All(areas, area => Assert.Equal("#f5f5f5", area.StrokeColor));
        Assert.Equal(new[] { "#ADD8E6", "#ADD8E6", "#E9967A" }, areas.Select(shape => shape.FillColor));
        var labels = container.Components.OfType<TextObject>().Where(t => t.Name.StartsWith("Map1_Label", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, labels.Length);
        Assert.Equal("West\n" + 10d.ToString("C2", System.Globalization.CultureInfo.CurrentCulture), labels[0].Text);
        Assert.Equal("Segoe UI", labels[0].FontFamily);
        Assert.Equal(9d, labels[0].FontSize);
    }

    /// <summary>读取由矩形与小岛组成的最小合法地图，两个测试共用相同地理范围。</summary>
    private static async Task<MapObject> ReadRegionMapAsync(bool showValues)
    {
        const string geometry = """
            {"type":"FeatureCollection","features":[
              {"type":"Feature","properties":{"name":"West","v":10},"geometry":{"type":"MultiPolygon",
               "coordinates":[[[[0,0],[4,0],[4,5],[0,5],[0,0]]],[[[4.5,0],[5,0],[5,1],[4.5,1],[4.5,0]]]]}},
              {"type":"Feature","properties":{"name":"East","v":40},"geometry":{"type":"Polygon",
               "coordinates":[[[6,0],[10,0],[10,5],[6,5],[6,0]]]}}]}
            """;
        string layer = showValues
            ? """ArtsReport.ValueField="v" LabelFormat="C" ColorRanges.StartColor="LightBlue" ColorRanges.MiddleColor="Khaki" ColorRanges.EndColor="DarkSalmon" ColorRanges.RangesAsString="auto&#10;auto&#10;auto" DefaultShapeStyle.BorderColor="WhiteSmoke" """
            : """Palette="Pastel" """;
        string frx = $"""
            <Report><ReportPage Name="P"><ReportTitleBand Name="Title" Height="340.2">
              <MapObject Name="Map1" Width="378" Height="302.4" MercatorProjection="false" OffsetY="37.8">
                <MapLayer Name="Layer" BoxAsString="0,0,10,5" DefaultShapeStyle.Font="Segoe UI, 9pt"
                          ArtsReport.GeoJson='{geometry}' {layer}/>
              </MapObject>
            </ReportTitleBand></ReportPage></Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(frx));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
        return Assert.IsType<MapObject>(report.Pages[0].Bands[0].Components[0]);
    }

    /// <summary>FRX、XML、JSON 往返保留投影、分析列、色标与几何，修改原始地图不改变已准备页。</summary>
    [Fact]
    public async Task EmbeddedMapRoundTripsAndFreezesVectorGeometry()
    {
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using FileStream input = File.OpenRead(Sample);
        ReportDocument document = await templates.LoadAsync(input, Sample);
        MapObject original = Assert.IsType<MapObject>(document.Pages[0].Bands[0].Components[1]);
        original.Aggregate = ReportTotalKind.CountDistinct;
        original.Mercator = false;
        original.KeyField = "城市码";
        original.HighColor = "#113344";
        foreach (string filename in new[] { "map.frx", "map.artsreport.xml", "map.artsreport.json" })
        {
            using MemoryStream output = new();
            await templates.SaveAsync(output, filename, document);
            output.Position = 0;
            ReportDocument saved = await templates.LoadAsync(output, filename);
            MapObject map = Assert.IsType<MapObject>(saved.Pages[0].Bands[0].Components[1]);
            Assert.Equal(original.GeoJson, map.GeoJson);
            Assert.Equal(original.KeyField, map.KeyField);
            Assert.False(map.Mercator);
            Assert.Equal(original.Aggregate, map.Aggregate);
            Assert.Equal(original.HighColor, map.HighColor);
        }
        using Report report = new();
        await report.LoadAsync(Sample);
        await report.PrepareAsync();
        Assert.IsType<MapObject>(report.Document.Pages[0].Bands[0].Components[1]).GeoJson = "";
        using MemoryStream snapshot = new();
        await report.SavePreparedAsync(snapshot);
        snapshot.Position = 0;
        using Report reopened = new();
        await reopened.LoadPreparedAsync(snapshot);
        RenderContext context = new() { LayoutDocument = reopened.PreparedPages! };
        string html = WebUtility.HtmlDecode(Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content));
        foreach (var text in new[] { "西区 46", "北区 82", "南区 25" }) Assert.Contains(text, html);
        XDocument svg = XDocument.Parse(Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content).TrimStart('\uFEFF'));
        Assert.Equal(3, svg.Descendants().Count(x => x.Name.LocalName == "polygon"));
        Assert.True((await new PdfReportExporter().RenderAsync(context)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(context)).Content.Length > 500);
    }

    /// <summary>一个空间键对应多行时先聚合，空值不参与数值统计。无匹配的区域不可回退到历史值。</summary>
    /// <param name="kind">聚合函数。</param>
    /// <param name="expected">地区统计值。</param>
    [Theory]
    [InlineData(ReportTotalKind.Sum, "15")]
    [InlineData(ReportTotalKind.Avg, "5")]
    [InlineData(ReportTotalKind.Count, "4")]
    [InlineData(ReportTotalKind.CountDistinct, "2")]
    [InlineData(ReportTotalKind.Min, "3")]
    [InlineData(ReportTotalKind.Max, "9")]
    public async Task JoinAggregatesBeforeColoring(ReportTotalKind kind, string expected)
    {
        using Report report = new();
        await report.LoadAsync(Sample);
        var map = Assert.IsType<MapObject>(report.Document.Pages[0].Bands[0].Components[1]);
        map.Aggregate = kind;
        map.ShowLegend = false;
        ReportDataTable table = new("Sales", new object?[] { 3, 3, null, 9 }.Select(x =>
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = " 西区 ", ["Value"] = x })));
        var components = MapGeometry.Create(map, table).Components;
        Assert.Equal(new[] { "西区 " + expected, "北区", "南区" }, components.OfType<TextObject>().Select(t => t.Text));
        Assert.Equal(2, components.OfType<ShapeObject>().Count(s => s.FillColor == "#DDE4E9"));
    }

    /// <summary>原生单图层经纬度引用按表名拆解，数据标签不会作为表达式执行。靠北的点在上方。</summary>
    [Fact]
    public async Task PointLayerAcceptsSimpleFieldsAndKeepsLabelsLiteral()
    {
        const string layer = """<MapLayer SpatialSource="ApplicationData" DataSource="Stores" LongitudeValue="[Stores.Lon]" LatitudeValue="[Stores.Lat]" LabelValue="[Stores.Shop]" AnalyticalValue="[Stores.Qty]"/>""";
        var map = Assert.IsType<MapObject>((await LoadAsync(layer)).Pages[0].Bands[0].Components[0]);
        Assert.Equal("Stores", map.DataSourceName);
        map.ShowLegend = false;
        ReportDataTable table = new("Stores", [
            new(new Dictionary<string, object?> { ["Lon"] = 120, ["Lat"] = 89, ["Shop"] = "[1+2]", ["Qty"] = -1 }),
            new(new Dictionary<string, object?> { ["Lon"] = 115, ["Lat"] = 20, ["Shop"] = "二店", ["Qty"] = 1 })]);
        var components = MapGeometry.Create(map, table).Components;
        var points = components.OfType<ShapeObject>().ToArray();
        Assert.Equal(2, points.Length);
        Assert.True(points[0].Top < points[1].Top && points[0].Left > points[1].Left);
        Assert.Equal(map.LowColor, points[0].FillColor);
        Assert.Equal(map.HighColor, points[1].FillColor);
        Assert.Contains(components.OfType<TextObject>(), label => label.Text == "[1+2] -1" && !label.AllowExpressions);
    }

    /// <summary>通过产品入口实际登记表并渲染原生点图，方括号和尖括号是数据的一部分。</summary>
    [Fact]
    public async Task RegisteredTableReachesTheRenderedMap()
    {
        using Report report = new();
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "point-map.frx"));
        report.RegisterData("Stores", new[] { ("东店", 121.3, 31.2, 25), ("[1+2]<西>", 118.1, 29.6, 19) },
            row => new Dictionary<string, object?> { ["Shop"] = row.Item1, ["Lon"] = row.Item2, ["Lat"] = row.Item3, ["Orders"] = row.Item4 });
        await report.PrepareAsync();
        var output = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = report.PreparedPages! });
        string html = Encoding.UTF8.GetString(output.Content);
        Assert.Contains("东店 25", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("<西>", html);
        Assert.Contains("[1+2]<西> 19", WebUtility.HtmlDecode(html));
    }

    /// <summary>地图上的脚本、隐藏图层与显式空路径需要按原有加载语义处理。</summary>
    [Fact]
    public async Task HiddenNativeLayerStaysHidden()
    {
        var report = await LoadAsync("<MapLayer SpatialSource='ApplicationData' DataSource='Shops' Visible='false' Shapefile=''/>");
        Assert.False(Assert.IsType<MapObject>(report.Pages[0].Bands[0].Components[0]).IsVisible);
    }

    /// <summary>拒绝对外部路径、跨表表达式和多个图层的不完整转换。</summary>
    /// <param name="layer">待检验的模板片段。</param>
    [Theory]
    [InlineData("<MapLayer Shapefile='outside.shp'/>")]
    [InlineData("<MapLayer SpatialSource='ApplicationData' DataSource='A' LongitudeValue='[B.Lon]'/>")]
    [InlineData("<MapLayer/><MapLayer/>")]
    public async Task StrictLoadRefusesUnknownSource(string layer) =>
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => LoadAsync(layer));

    /// <summary>当包围盒中心落在内湖时，区域标注中心应移至有填色的陆地。</summary>
    [Fact]
    public void PolygonLabelsAreOutsideHoles()
    {
        const string json = """{"type":"Feature","properties":{"Name":"陆地"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[10,0],[10,10],[0,10],[0,0]],[[3,3],[7,3],[7,7],[3,7],[3,3]]]}}""";
        var box = MapGeometry.Create(new MapObject { Width = 100, Height = 100, GeoJson = json, Mercator = false });
        var label = Assert.Single(box.Components.OfType<TextObject>());
        double x = label.Left + label.Width / 2, y = label.Top + label.Height / 2;
        Assert.True(Math.Abs(x - 50) >= 15.6 || Math.Abs(y - 50) >= 15.6);
    }

    /// <summary>格式、闭环或坐标错误不能产生误导性的空地图。</summary>
    /// <param name="json">格式或坐标不正确的图形。</param>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"type\":\"Point\",\"coordinates\":[181,2]}")]
    [InlineData("{\"type\":\"MultiLineString\",\"coordinates\":[]}")]
    [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[0,0],[2,1],[1,2],[1,1]]]}")]
    [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[0,0],[0,1],[0,2],[0,0]]]}")]
    public void InvalidGeometryFailsBeforePainting(string json) =>
        Assert.Throws<ReportLayoutException>(() => MapGeometry.Create(new MapObject { Width = 120, Height = 60, GeoJson = json }));

    /// <summary>无效图层与过期的异步操作不能破坏原有图形，成功修改后可以撤销。</summary>
    [Fact]
    public async Task DesignerLayerChangesAreAtomicAndUndoable()
    {
        DesignerState state = new();
        state.AddMap();
        var map = Assert.IsType<MapObject>(state.SelectedComponent);
        string previous = map.GeoJson;
        Assert.NotEmpty(state.ReplaceMapLayer(map, "{}"));
        Assert.NotEmpty(state.ReplaceMapLayer(map, """{"type":"FeatureCollection","features":[]}"""));
        Assert.Equal(previous, map.GeoJson);
        Assert.Empty(state.ReplaceMapLayer(map, """{"type":"Point","coordinates":[121,32]}"""));
        Assert.NotEqual(previous, map.GeoJson);
        await state.UndoAsync();
        Assert.Equal(previous, Assert.IsType<MapObject>(state.SelectedComponent).GeoJson);
        Assert.NotEmpty(state.ReplaceMapLayer(map, ""));
        Assert.Throws<OperationCanceledException>(() => MapGeometry.Create(map, token: new CancellationToken(true)));
    }

    /// <summary>从内存严格读取一个小型地图模板。</summary>
    private static async Task<ReportDocument> LoadAsync(string layer)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes($"<Report><ReportPage Name='P'><ReportTitleBand Name='T' Height='200'><MapObject Name='M' Width='290' Height='170'>{layer}</MapObject></ReportTitleBand></ReportPage></Report>"));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new ReportLoadOptions { RejectUnsupportedContent = true });
    }
}
