using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>仪表的模型往返、当前行求值及准备后读数验证。</summary>
public sealed class GaugeTests
{
    private static string Sample => Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "gauges.frx");

    /// <summary>同一模板支持 FRX、静态 XML 和源生成 JSON 往返，保留仪表类型和负值。</summary>
    [Theory]
    [InlineData("g.frx")]
    [InlineData("g.artsreport.xml")]
    [InlineData("g.artsreport.json")]
    public async Task TemplatesRetainGauges(string name)
    {
        var service = new ReportTemplateService([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using var input = File.OpenRead(Sample);
        var doc = await service.LoadAsync(input, Sample);
        var gauge = doc.Pages[0].Bands[0].Components.OfType<GaugeObject>().First();
        gauge.Expression = "[Parameters.Progress]";
        using MemoryStream file = new();
        await service.SaveAsync(file, name, doc);
        file.Position = 0;
        var saved = await service.LoadAsync(file, name);
        var items = saved.Pages[0].Bands[0].Components.OfType<GaugeObject>().ToArray();
        Assert.Equal([GaugeKind.Radial, GaugeKind.Linear, GaugeKind.Simple], items.Select(i => i.Kind));
        Assert.Contains("Progress", items[0].Expression);
        Assert.Equal(-10, items[1].Value);
        Assert.Equal(-50, items[1].Minimum);
    }

    /// <summary>自有准备页冻结已求值的读数，重开不依赖源对象。</summary>
    [Fact]
    public async Task PreparedGraphicsRemainVisible()
    {
        using Report report = new();
        await report.LoadAsync(Sample);
        await report.PrepareAsync();
        using MemoryStream stream = new();
        await report.SavePreparedAsync(stream);
        stream.Position = 0;
        using Report reopened = new();
        await reopened.LoadPreparedAsync(stream);
        var html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = reopened.PreparedPages! });
        string text = Encoding.UTF8.GetString(html.Content);
        Assert.Contains("polyline", text);
        Assert.Contains("polygon", text);
        foreach (string v in new[] { "74", "-10", "82" }) Assert.Contains(">" + v + "<", text);
    }

    /// <summary>从真实行上下文取值，不把超出量程的读数强制改为上限。</summary>
    [Fact]
    public async Task BindsCurrentRows()
    {
        var state = new ArtsReport.Designer.WebAssembly.State.DesignerState();
        var doc = state.Report;
        doc.DataSources[0].Source = """[{"Value":-6},{"Value":137}]""";
        doc.Pages[0].Bands.Single(b => b.Kind == ReportBandKind.Data).Components.Add(
            new GaugeObject { Kind = GaugeKind.Simple, Name = "Meter", Width = 40, Height = 12, Expression = "[Fields.Value]" });
        string preview = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains(">-6<", preview);
        Assert.Contains(">137<", preview);
    }

    /// <summary>深层容器保持局部坐标、子级可导出状态及父级打印限制。旧版本不得伪装拥有新元数据。</summary>
    [Fact]
    public async Task NestedSnapshotsKeepLocalCoordinatesAndPermissions()
    {
        using Report report = new();
        await report.LoadAsync(Sample);
        var band = report.Document.Pages[0].Bands[0];
        band.Components = [new ContainerObject
        {
            Name = "A", Left = 12, Top = 4, Width = 72, Height = 45, Printable = false,
            Components = [new ContainerObject
            {
                Name = "B", Left = 7, Top = 3, Width = 50, Height = 30,
                Components = [new TextObject { Name = "Label", Text = "保留", Left = 2, Top = 5, Width = 27, Height = 9, Exportable = false }],
            }],
        }];
        await report.PrepareAsync();
        using MemoryStream stream = new();
        await report.SavePreparedAsync(stream);
        stream.Position = 0;
        using Report reopened = new();
        await reopened.LoadPreparedAsync(stream);
        var parent = reopened.PreparedPages!.Pages[0].Bands[0].Components.Single();
        Assert.False(parent.Printable);
        var child = parent.GetChildren().Single();
        Assert.Equal(7, child.Bounds.Left, 6);
        var label = child.GetChildren().Single();
        Assert.Equal(2, label.Bounds.Left, 6);
        Assert.Equal(5, label.Bounds.Top, 6);
        Assert.False(label.Exportable);
        string xml = Encoding.UTF8.GetString(stream.ToArray());
        const string version = "ArtsReport.SnapshotVersion=\"9\"";
        Assert.Contains(version, xml);
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes(xml.Replace(version, "ArtsReport.SnapshotVersion=\"8\"")));
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(invalid));
    }

    /// <summary>零量程、非数和未知样式均拒绝生成几何。</summary>
    [Fact]
    public void InvalidInputIsRejected()
    {
        Assert.Throws<ReportLayoutException>(() => GaugeGeometry.Create(new() { Minimum = 100 }, 10));
        Assert.Throws<ReportLayoutException>(() => GaugeGeometry.Create(new(), double.NaN));
        Assert.Throws<ReportLayoutException>(() => GaugeGeometry.Create(new() { Kind = (GaugeKind)9 }, 0));
    }
}
