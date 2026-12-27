using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>从原生直线组成的明细网格验证省略尺寸、反向绘制和跨行接缝。</summary>
public sealed class FrxGridLineTests
{
    /// <summary>省略轴表示零位移。保存重开仍应保留有符号的设计坐标和合法的零宽或零高。</summary>
    /// <returns>完成严格读取、模板校验与往返检查的任务。</returns>
    [Fact]
    public async Task SignedOffsetsSurviveRoundTripWithoutInventingThickness()
    {
        var report = await LoadAsync();
        var serializer = new FrxReportTemplateSerializer();
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var reopened = await serializer.ReadAsync(output, new() { RejectUnsupportedContent = true });
        foreach (var model in new[] { report, reopened })
        {
            var lines = model.Pages[0].Bands[0].Components.OfType<LineObject>().ToArray();
            Assert.Equal([0d, 0d, 0d, 60d, -60d], lines.Select(line => Math.Round(line.Width, 5)));
            Assert.Equal([10d, -10d, 10d, 0d, 0d], lines.Select(line => Math.Round(line.Height, 5)));
            Assert.DoesNotContain(new ReportTemplateValidator().Validate(model),
                issue => issue.Code is "COMPONENT_SIZE_INVALID" or "COMPONENT_OUT_OF_BOUNDS");
        }
    }

    /// <summary>横线不占额外行高，反向边在准备页使用非负外框，三条记录在同一页首尾相接。</summary>
    /// <returns>完成逐行毫米坐标检查的任务。</returns>
    [Fact]
    public async Task RepeatedRowsShareEdgesAndDoNotMoveTheirText()
    {
        var report = await LoadAsync();
        var page = Assert.Single((await new ReportLayoutEngine().LayoutAsync(report, new())).Pages);
        Assert.Equal(3, page.Bands.Count);
        for (int row = 0; row < page.Bands.Count; row++)
        {
            var band = page.Bands[row];
            double top = 5 + row * 10;
            Assert.Equal(top, band.Bounds.Top, 5);
            Assert.Equal(10, band.Bounds.Height, 5);
            var parts = band.Components.ToDictionary(item => item.SourceName);
            Assert.Equal(top, parts["Divider"].Bounds.Top, 5);
            Assert.Equal(10, parts["Divider"].Bounds.Height, 5);
            Assert.Equal(5, parts["Lower"].Bounds.Left, 5);
            Assert.Equal(60, parts["Lower"].Bounds.Width, 5);
            Assert.Equal(top + 10, parts["Lower"].Bounds.Top, 5);
            Assert.Equal(top, parts["Stamp"].Bounds.Top, 5);
        }
    }

    /// <summary>按整条边扫描实际位图，同时检查网页和独立矢量图的端点方向，防止零轴被裁掉。</summary>
    /// <returns>完成三种网格输出及 PDF 导出的任务。</returns>
    [Fact]
    public async Task GridStrokesReachEachIntersection()
    {
        var layout = await new ReportLayoutEngine().LayoutAsync(await LoadAsync(), new());
        var context = new RenderContext { LayoutDocument = layout };
        using var pixels = SKBitmap.Decode((await new PngReportExporter().RenderAsync(context)).Content);
        foreach (int x in new[] { 5, 30, 65 })
            for (int y = Pixel(5) + 1; y < Pixel(35) - 1; y++)
                Assert.True(HasStroke(pixels, Pixel(x), y, true), $"竖线 {x} mm 在第 {y} 像素处中断。");
        foreach (int y in new[] { 5, 15, 25, 35 })
            for (int x = Pixel(5) + 1; x < Pixel(65) - 1; x++)
                Assert.True(HasStroke(pixels, x, Pixel(y), false), $"横线 {y} mm 在第 {x} 像素处中断。");

        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        foreach (string markup in new[] { svg, html })
        {
            var lines = markup.Split("<line ", StringSplitOptions.None).Skip(1)
                .Select(part => XElement.Parse("<line " + part[..part.IndexOf("/>", StringComparison.Ordinal)] + "/>")).ToArray();
            Assert.Equal(15, lines.Length);
            Assert.Equal(9, lines.Count(line => line.Attribute("x1")!.Value == line.Attribute("x2")!.Value
                && line.Attribute("y1")!.Value != line.Attribute("y2")!.Value));
            Assert.Equal(6, lines.Count(line => line.Attribute("y1")!.Value == line.Attribute("y2")!.Value
                && line.Attribute("x1")!.Value != line.Attribute("x2")!.Value));
        }
        Assert.NotEmpty((await new PdfReportExporter().RenderAsync(context)).Content);
    }

    /// <summary>负向竖线和横线的线帽固定于原物理起点。准备文件重开不接受负尺寸，也不能丢失颜色或方向。</summary>
    /// <returns>完成准备、保存和重新读取的任务。</returns>
    [Fact]
    public async Task NegativeOffsetsKeepCapsAtPhysicalEndsInPreparedPages()
    {
        using var report = await Report.FromStringAsync("""
            <Report><ReportPage Name="Sheet"><ReportTitleBand Name="Header" Height="37.8">
              <LineObject Name="Up" Top="37.8" Height="-37.8" StartCap.Style="Arrow"/>
              <LineObject Name="Back" Left="75.6" Width="-75.6" EndCap.Style="Circle"/>
              <LineObject Name="Slope" Top="37.8" Width="75.6" Height="-37.8" Diagonal="true" EndCap.Style="Diamond"/>
            </ReportTitleBand></ReportPage></Report>
            """, "edges.frx");
        await report.PrepareAsync();
        using var stream = new MemoryStream();
        await report.SavePreparedAsync(stream);
        stream.Position = 0;
        using var loaded = new Report();
        await loaded.LoadPreparedAsync(stream);
        var parts = loaded.PreparedPages!.Pages[0].Bands[0].Components;
        Assert.Equal(LineCapStyle.Arrow, Assert.IsType<LineLayoutContent>(parts[0].Content).EndCap.Style);
        Assert.Equal(LineCapStyle.Circle, Assert.IsType<LineLayoutContent>(parts[1].Content).StartCap.Style);
        var slope = Assert.IsType<LineLayoutContent>(parts[2].Content);
        Assert.True(slope.Reverse);
        Assert.Equal(LineCapStyle.Diamond, slope.EndCap.Style);
    }

    /// <summary>只保存直线事件订阅，不求值处理器。声明式可见条件仍由每行的基础求值器决定。</summary>
    /// <returns>核对事件名及显式可见性的任务。</returns>
    [Fact]
    public async Task ConditionalLineHonorsVisibilityAndPreservesItsEventBindings()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("""
            <Report><ReportPage Name="Sheet"><ReportTitleBand Name="Header" Height="37.8">
              <LineObject Name="Mark" Top="18.9" Width="75.6" VisibleExpression="[Enabled]"
                BeforePrintEvent="Toggle" AfterDataEvent="Toggle" AfterPrintEvent="Toggle"/>
              <LineObject Name="Boundary" Width="75.6"/>
            </ReportTitleBand></ReportPage></Report>
            """));
        var serializer = new FrxReportTemplateSerializer();
        var report = await serializer.ReadAsync(input, new() { RejectUnsupportedContent = true });
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var reopened = await serializer.ReadAsync(output, new());
        var mark = Assert.IsType<LineObject>(reopened.Pages[0].Bands[0].Components[0]);
        Assert.Equal(["AfterData", "AfterPrint", "BeforePrint"], mark.ScriptEvents.Select(item => item.EventName).Order(StringComparer.Ordinal));
        Assert.All(mark.ScriptEvents, item => Assert.Equal("Toggle", item.Code));
        foreach (bool enabled in new[] { false, true })
        {
            var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new() { EvaluateExpression = (_, _) => enabled });
            var parts = layout.Pages[0].Bands[0].Components;
            Assert.Equal(enabled, parts[0].IsVisible);
            Assert.True(parts[1].IsVisible);
        }
    }

    /// <summary>明细带分段时，切点横线只出现一次，反向竖线在两页均接到行边。上留白只影响第一页的文字起点。</summary>
    /// <returns>核对两页的线段归属和五行文字顺序的任务。</returns>
    [Fact]
    public async Task PageBreakRetainsFirstLastAndSharedLines()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("""
            <Report><ReportPage Name="Sheet" PaperHeight="27" TopMargin="5" BottomMargin="5">
              <DataBand Name="Rows" Height="102.06" RowCount="1" CanBreak="true">
                <LineObject Name="TopEdge" Width="75.6"/>
                <LineObject Name="Cut" Width="75.6" Top="60.48"/>
                <LineObject Name="Last" Width="75.6" Top="102.06"/>
                <LineObject Name="Up" Left="75.6" Top="102.06" Height="-102.06"/>
                <TextObject Name="Body" Width="75.6" Height="102.06" Text="A&#10;B&#10;C&#10;D&#10;E"
                  LineHeight="18.89763779527559" CanBreak="true" Padding="3.78,3.78,3.78,3.78"/>
              </DataBand>
            </ReportPage></Report>
            """));
        var model = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(model, new());
        Assert.Equal(2, layout.Pages.Count);
        var first = Assert.Single(layout.Pages[0].Bands).Components;
        var second = Assert.Single(layout.Pages[1].Bands).Components;
        Assert.Equal(["TopEdge", "Cut", "Up", "Body"], first.Select(item => item.SourceName));
        Assert.Equal(["Last", "Up", "Body"], second.Select(item => item.SourceName));
        Assert.Equal(5, first[^2].Bounds.Top, 5);
        Assert.Equal(5, second[^2].Bounds.Top, 5);
        Assert.Equal(16, first[^2].Bounds.Height, 5);
        Assert.Equal(11, second[^2].Bounds.Height, 5);
        Assert.Equal(first[1].Bounds.Top, first[^2].Bounds.Bottom, 5);
        Assert.Equal(second[0].Bounds.Top, second[^2].Bounds.Bottom, 5);
        Assert.Equal(6, first[^1].Bounds.Top, 5);
        Assert.Equal(5, second[^1].Bounds.Top, 5);
        Assert.Equal("A\nB\nC", Assert.IsType<TextLayoutContent>(first[^1].Content).Text);
        var continuation = Assert.IsType<TextLayoutContent>(second[^1].Content);
        Assert.Equal("D\nE", continuation.Text);
        Assert.Equal(1, continuation.Padding!.Left, 5);
        Assert.Equal(0, continuation.Padding.Top);
    }

    /// <summary>读取只包含内联文字和直线的离线样例，禁止跳过未知组件。</summary>
    /// <returns>保留设计坐标的模板对象。</returns>
    private static async Task<ReportDocument> LoadAsync()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "signed-grid-lines.frx"));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions { RejectUnsupportedContent = true });
    }

    /// <summary>将纸面坐标换算为默认 PNG 画布中最近的像素位置。</summary>
    /// <param name="millimeters">距纸张边缘的毫米数。</param>
    /// <returns>最近的像素位置。</returns>
    private static int Pixel(double millimeters) => (int)Math.Round(LayoutUnitConverter.MillimetersToPixels(millimeters));

    /// <summary>笔画中心可落在像素之间，沿法向容许一像素抗锯齿偏差。</summary>
    /// <param name="bitmap">待测的白底位图。</param>
    /// <param name="x">预期横坐标，单位像素。</param>
    /// <param name="y">预期纵坐标，单位像素。</param>
    /// <param name="vertical">竖线沿横向搜索，横线沿纵向搜索。</param>
    /// <returns>附近能找到至少一个深色像素时为真。</returns>
    private static bool HasStroke(SKBitmap bitmap, int x, int y, bool vertical)
        => Enumerable.Range(-1, 3).Any(d => bitmap.GetPixel(vertical ? x + d : x, vertical ? y : y + d).Red < 180);
}
