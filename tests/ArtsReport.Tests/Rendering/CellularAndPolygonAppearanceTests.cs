using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Rendering;

/// <summary>用独立 FRX 片段核对分格排版、形状画刷及其经过保存后在画布和打印预览中的表现。</summary>
public sealed class CellularAndPolygonAppearanceTests
{
    /// <summary>格阵留白不参与分栏。关闭按词折行只取消单词边界，连续字符仍要排入后续格阵。</summary>
    /// <param name="roundTrip">是否先保存并从 FRX 重开。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CellGeometryAndLineBreaksAreSharedByCanvasAndPrint(bool roundTrip)
    {
        var (report, layout, html) = await RenderAsync("""
            <CellularTextObject Name="Wrap" Width="283.5" Height="85.05" Font="Arial, 14pt" Text="Text with WordWrap" Border.Style="Dash" Border.Color="100, 170, 180" Border.Width="2"/>
            <CellularTextObject Name="Flow" Top="90" Width="283.5" Height="85.05" Font="Arial, 14pt" Text="Text without WordWrap" WordWrap="false"/>
            <CellularTextObject Name="Align" Top="180" Width="283.5" Height="122.85" Font="Arial, 14pt" Text="This text is aligned to the right side" HorzAlign="Right"/>
            <CellularTextObject Name="Middle" Top="310" Width="283.5" Height="122.85" Font="Arial, 14pt" Text="This text is centered" HorzAlign="Center"/>
            <CellularTextObject Name="Spacing" Top="440" Width="453.6" Height="28.35" Font="Arial, 14pt" Text="Cell spacing" HorzSpacing="7.56" Border.Style="Dot"/>
            <CellularTextObject Name="Large" Top="475" Width="453.6" Height="37.8" CellWidth="37.8" CellHeight="37.8" Text="Large cells"/>
            """, roundTrip);
        var band = Assert.Single(Assert.Single(layout.Pages).Bands);
        var rows = new Dictionary<string, string[]>
        {
            ["Wrap"] = ["Text with_", "WordWrap__", "__________"],
            ["Flow"] = ["Text witho", "ut WordWra", "p_________"],
            ["Align"] = ["_This text", "is aligned", "____to the", "right side"],
            ["Middle"] = ["This text_", "____is____", "_centered_", "__________"],
            ["Spacing"] = ["Cell spacing"],
            ["Large"] = ["Large cells_"],
        };
        foreach (var source in report.Pages[0].Bands[0].Components.Cast<CellularTextObject>())
        {
            var placed = Assert.Single(band.Components, c => c.SourceName == source.Name);
            var content = Assert.IsType<TextLayoutContent>(placed.Content);
            var canvas = DesignerComponentVisualBuilder.GetCellularPreviewCells(source);
            Assert.Equal(canvas, content.Cells.Select(c => c.Text).ToArray());
            Assert.Equal(string.Concat(rows[source.Name]), string.Concat(canvas.Select(c => c == "" ? "_" : c)));
            Assert.Equal(source.Name == "Large" ? 10 : 7.5, content.Cells[0].Bounds.Width, 4);
            Assert.Equal(source.Name == "Large" ? 10 : 7.5, content.Cells[0].Bounds.Height, 4);
            if (source.Name == "Spacing") Assert.Equal(9.5, content.Cells[1].Bounds.Left, 4);
        }
        Assert.Contains("stroke=\"#64aab4\" stroke-width=\"2\" stroke-dasharray=\"6 2\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stroke=\"#000000\" stroke-width=\"1\" stroke-dasharray=\"1 1\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, Regex.Matches(html, "class=\"cellular-borders\"").Count);
        Assert.Contains("border-left:0;", html);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        Assert.Contains("stroke-dasharray=\"6 2\"", Encoding.UTF8.GetString(svg.Content));
        Assert.Contains("stroke-dasharray=\"1 1\"", Encoding.UTF8.GetString(svg.Content));
    }

    /// <summary>将贝塞尔锚点和渐变、斜线同时往返保存；图形独立引用自己的画刷，不污染外接矩形。</summary>
    /// <param name="roundTrip">是否先通过 FRX 保存再打开。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CurvesAndClosedPolygonsKeepLocalFills(bool roundTrip)
    {
        var (report, layout, html) = await RenderAsync("""
            <PolygonObject Name="Radial" Width="100" Height="100" Fill="PathGradient" Fill.CenterColor="SkyBlue" Fill.EdgeColor="White" Fill.Style="Elliptic" PolyPoints_v2="0/50/R/25/-40|100/50/L/-25/-40|50/100"/>
            <PolygonObject Name="Fade" Left="110" Width="100" Height="100" Fill="LinearGradient" Fill.StartColor="OrangeRed" Fill.EndColor="LimeGreen" Fill.Angle="315" Fill.Focus="1" Fill.Contrast="1" PolyPoints_v2="50/0|100/100|0/100"/>
            <PolygonObject Name="Stripe" Left="220" Width="100" Height="100" Fill="Hatch" Fill.Style="BackwardDiagonal" Fill.ForeColor="Black" Fill.BackColor="White" PolyPoints_v2="50/0|100/100|0/100"/>
            <PolygonObject Name="Center" Left="330" Width="100" Height="100" Fill="LinearGradient" Fill.StartColor="130, 180, 130" Fill.EndColor="White" Fill.Angle="0" Fill.Focus="0.49" Fill.Contrast="1" PolyPoints_v2="50/0|100/100|0/100"/>
            """, roundTrip);
        var sources = report.Pages[0].Bands[0].Components.Cast<ShapeObject>().ToArray();
        var rendered = layout.Pages[0].Bands[0].Components;
        Assert.Equal(4, rendered.Count);
        Assert.True(sources[0].Points.Count > 3);
        Assert.Equal("#87ceeb", sources[0].FillColor, ignoreCase: true);
        Assert.Equal(315, sources[1].FillPattern!.Angle);
        Assert.Equal(ShapeFillPatternKind.BackwardDiagonal, sources[2].FillPattern!.Kind);
        Assert.Equal(.49, sources[3].FillPattern!.Focus);
        for (int i = 0; i < sources.Length; i++)
        {
            var shape = Assert.IsType<ShapeLayoutContent>(rendered[i].Content);
            Assert.Null(rendered[i].Background);
            Assert.Equal(sources[i].FillPattern, shape.FillPattern);
            Assert.NotSame(sources[i].FillPattern, shape.FillPattern);
        }
        Assert.Equal(4, Regex.Matches(html, "fill=\"url\\(#shape-brush-[0-9A-F]+\\)\"").Select(m => m.Value).Distinct().Count());
        Assert.Contains("<radialGradient", html);
        Assert.Contains("stop-color=\"#FF4500\"", html);
        Assert.Contains("stop-color=\"#32CD32\"", html);
        Assert.Contains("offset=\"0.49\" stop-color=\"#FFFFFF\"", html);
        Assert.Contains("patternUnits=\"userSpaceOnUse\"", html);
        Assert.Contains("M-1 9L9 -1", html);
        RenderContext context = new() { LayoutDocument = layout };
        string svg = Encoding.UTF8.GetString((await new SvgReportExporter().RenderAsync(context)).Content);
        Assert.Contains("<radialGradient", svg);
        Assert.Contains("<linearGradient", svg);
        Assert.Contains("patternUnits=\"userSpaceOnUse\"", svg);
        using var pixels = SKBitmap.Decode((await new PngReportExporter().RenderAsync(context)).Content);
        Assert.Contains(pixels.Pixels, p => p.Blue > 220 && p.Green > 190 && p.Red < 155);
        Assert.Contains(pixels.Pixels, p => p.Red > 225 && p.Green < 110 && p.Blue < 25);
        Assert.Contains(pixels.Pixels, p => p.Green > 160 && p.Red < 125 && p.Blue < 90);
        var pdf = await new PdfReportExporter().RenderAsync(context);
        Assert.True(pdf.Content.AsSpan().StartsWith("%PDF"u8));
    }

    /// <summary>画布共用的 SVG 标记不能由颜色值插入活动元素或外部资源。</summary>
    [Fact]
    public void BrushAcceptsOnlyColorChannels()
    {
        var brush = ShapeSvgFill.Create(new(), "url(https://invalid.example/)<script>", 20, 20, 7);
        Assert.DoesNotContain("script", brush.Definition);
        Assert.DoesNotContain("https", brush.Definition);
        Assert.Contains("stop-color=\"#000000\"", brush.Definition);
    }

    private static async Task<(ReportDocument Document, ReportLayoutDocument Layout, string Html)> RenderAsync(string children, bool roundTrip)
    {
        string xml = $"""<Report><ReportPage Name="Sheet"><ReportTitleBand Name="Top" Height="550">{children}</ReportTitleBand></ReportPage></Report>""";
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        FrxReportTemplateSerializer serializer = new();
        var report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using var saved = new MemoryStream();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        return (report, layout, Encoding.UTF8.GetString(output.Content));
    }
}
