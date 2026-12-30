using System.Net;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>独立样例覆盖仪表无尺寸导入、刻度、角度、进度绑定和三格式重开，不依赖外部演示目录。</summary>
public sealed class GaugeScaleTests
{
    private const string Template = """
        <Report>
          <Dictionary>
            <TableDataSource Name="Stock" ReferenceName="Stock" Enabled="true">
              <Column Name="Amount" DataType="System.Int32"/>
            </TableDataSource>
          </Dictionary>
          <ReportPage Name="Sheet"><DataBand Name="Readings" DataSource="Stock" Height="360">
            <LinearGauge Name="Ruler" Scale.Font="Segoe UI, 9pt" Scale.MajorTicks.Color="105, 89, 73"
                Scale.MajorTicks.Width="3" Scale.MinorTicks.Color="30, 60, 90" Scale.MinorTicks.Width="2"
                Pointer.Fill.Color="230, 170, 50" Pointer.Height="60.48" Pointer.Width="22.68" Expression="[Stock.Amount]"/>
            <SimpleGauge Name="Dual" Left="340.2" Pointer.Height="15.12" Expression="[Stock.Amount]"/>
            <SimpleProgressGauge Name="Fill" Top="90.72" Minimum="10" Maximum="90" Value="75"
                Label.Text="75%" Label.Font="Arial, 11pt" Expression="[Stock.Amount]"/>
            <SimpleProgressGauge Name="Slider" Left="340.2" Top="90.72" Pointer.Type="Small"
                Pointer.Width="60.48" Label.Text="75%" Expression="[Stock.Amount]"/>
            <RadialGauge Name="Half" Top="189" Type="Semicircle" Position="Top" Border.Lines="All"
                Border.Color="Transparent" Scale.MajorTicks.Length="22.68" Scale.MinorTicks.Length="11.34"/>
            <RadialGauge Name="Dial" Left="340.2" Top="189" Position="Right" Border.Color="Gainsboro"
                Label.Text="Units" Label.Font="Segoe UI, 8pt" Expression="[Stock.Amount]"/>
          </DataBand></ReportPage>
        </Report>
        """;

    /// <summary>各类仪表使用自己的默认尺寸及量程样式，不把透明外圈重新写成黑色方框。</summary>
    /// <param name="file">保存后供加载入口选择编解码器的文件名。</param>
    /// <returns>读取、保存、重开及本地坐标校验任务。</returns>
    [Theory]
    [InlineData("sample.frx")]
    [InlineData("sample.artsreport.xml")]
    [InlineData("sample.artsreport.json")]
    public async Task ScaleAndPointerSettingsSurviveRoundTrip(string file)
    {
        var service = new ReportTemplateService([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(Template));
        using var saved = new MemoryStream();
        await service.SaveAsync(saved, file, await service.LoadAsync(source, "dial.frx"));
        saved.Position = 0;
        var document = await service.LoadAsync(saved, file);
        var instruments = document.Pages.Single().Bands.Single().Components.Cast<GaugeObject>().ToArray();
        Assert.Equal([GaugeKind.Linear, GaugeKind.Simple, GaugeKind.Progress, GaugeKind.Progress, GaugeKind.Radial, GaugeKind.Radial],
            instruments.Select(g => g.Kind));
        Assert.All(instruments, gauge =>
        {
            Assert.True(gauge.DetailedScale);
            Assert.Equal(gauge.Kind == GaugeKind.Radial ? 40 : 80, gauge.Width, 6);
            Assert.Equal(gauge.Kind == GaugeKind.Radial ? 40 : 20, gauge.Height, 6);
        });
        Assert.Equal("#695949", instruments[0].MajorTickColor);
        Assert.Equal("#1e3c5a", instruments[0].MinorTickColor);
        Assert.Equal(3, instruments[0].PointerWidth, 6);
        Assert.Equal(8, instruments[0].PointerHeight, 6);
        Assert.Equal("Arial", instruments[2].LabelFontFamily);
        Assert.Equal(11, instruments[2].LabelFontSize);
        Assert.True(instruments[3].SmallPointer);
        Assert.Equal(180, instruments[4].SweepAngle);
        Assert.Equal(ReportBorderLines.None, instruments[4].BorderLines);
        Assert.Equal(3, instruments[4].MajorTickLength, 6);
        Assert.Equal(1.5, instruments[4].MinorTickLength, 6);
        Assert.Equal(270, instruments[5].SweepAngle);
        Assert.Equal(90, instruments[5].Rotation);
        Assert.Equal("#dcdcdc", instruments[5].BorderColor);
        Assert.Equal("Units", instruments[5].LabelText);
    }

    /// <summary>读数处于四分之一量程时可通过指针尖端验证旋转与刻度分布，双侧量尺上下各有一套标值。</summary>
    /// <returns>校验输出图元身份、局部坐标和原始颜色。</returns>
    [Fact]
    public async Task ScaleLabelsAndNeedlesFollowTheDial()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(Template));
        var doc = await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
        var parts = doc.Pages[0].Bands[0].Components.Cast<GaugeObject>()
            .Select(g => GaugeGeometry.Create(g, 25).Components).ToArray();
        Assert.Equal(["0", "20", "40", "60", "80", "100"], parts[0].OfType<TextObject>().Select(t => t.Text));
        Assert.Equal(12, parts[1].OfType<TextObject>().Count());
        Assert.Equal(["0", "25", "50", "75", "100"], parts[4].OfType<TextObject>().Select(t => t.Text));
        Assert.Equal("Units", parts[5].OfType<TextObject>().Last().Text);
        var needle = Assert.Single(parts[4].OfType<ShapeObject>(), item => item.Kind == ShapeKind.Polygon);
        Assert.True(needle.Points[1].X < 50 && needle.Points[1].Y < 50);
        var rotated = Assert.Single(parts[5].OfType<ShapeObject>(), item => item.Kind == ShapeKind.Polygon);
        Assert.True(rotated.Points[1].X > 50 && rotated.Points[1].Y < 50);
        Assert.DoesNotContain(parts[4].OfType<ShapeObject>(), item => item.Name.EndsWith("_Face", StringComparison.Ordinal));
        Assert.Contains(parts[5].OfType<ShapeObject>(), item => item.Kind == ShapeKind.Ellipse && item.StrokeColor == "#dcdcdc");
        var slider = Assert.Single(parts[3].OfType<ShapeObject>());
        Assert.Equal(20, slider.Points[0].X, 6);
        Assert.Equal(30, slider.Points[1].X, 6);
    }

    /// <summary>两个不同行读数分别计算区间百分比、普通百分比和指针，不照抄模板中的百分比占位值。</summary>
    /// <returns>运行与设计器相同的授权数据预览入口。</returns>
    [Fact]
    public async Task PreviewComputesFreshPercentagesAndVectorLabels()
    {
        var editor = new DesignerState();
        await editor.OpenTemplateWithPreviewDataAsync(Template, "inventory.frx",
            """{"version":1,"dataSources":{"Stock":[{"Amount":30},{"Amount":50}]}}""");
        Assert.Null(editor.ErrorMessage);
        string html = WebUtility.HtmlDecode(await editor.PreviewHtmlAsync());
        Assert.Null(editor.ErrorMessage);
        Assert.Contains(">25%<", html);
        Assert.Contains(">30%<", html);
        Assert.Contains(">50%<", html);
        Assert.DoesNotContain(">75%<", html);
        Assert.Contains(">Units<", html);
        Assert.Contains("#695949", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#1e3c5a", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#e6aa32", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<polygon ", html);
        Assert.Contains("<polyline ", html);
        Assert.Contains("<ellipse ", html);
    }
}
