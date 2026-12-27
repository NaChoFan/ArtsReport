using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>验证旧版矢量页脚的特殊终点只影响当次导出，并覆盖原生标准节奏。</summary>
public sealed class PdfFooterLineTests
{
    /// <summary>同一准备结果先画图片、导出两种 PDF，再画图片。独立检查内容流中的直线终点，不能把普通页脚或正文变斜。</summary>
    /// <returns>等待读取合成模板、准备和四次实际导出。</returns>
    [Fact]
    public async Task OnlyLegacyPdfUsesExtendedFooterBounds()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "line-strokes.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var page = Assert.Single(report.Pages);
        var strokes = page.Bands.Single(band => band.Name == "Header").Components.Cast<LineObject>().ToArray();
        Assert.Equal(new[] { ReportBorderStyle.Dash, ReportBorderStyle.Dot, ReportBorderStyle.DashDot, ReportBorderStyle.DashDotDot, ReportBorderStyle.Custom },
            strokes.Select(line => LineDashPattern.GetStyle(line.DashPattern)));
        Assert.Equal("#b22222", strokes[0].Color);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var footer = Assert.Single(layout.Pages).Bands.Single(band => band.Kind == ReportBandKind.PageFooter);
        var extended = footer.Components.Single(item => item.SourceName == "Extended");
        Assert.True(extended.GrowToBottom);
        Assert.Equal(10, extended.Bounds.Height, 6);
        Assert.False(Assert.IsType<LineLayoutContent>(extended.Content).Diagonal);

        RenderContext context = new() { LayoutDocument = layout };
        var images = new PngReportExporter();
        byte[] before = (await images.RenderAsync(context)).Content;
        var pdf = new PdfReportExporter();
        context.FormatOptions = new PdfExportOptions { UseLegacyPageFooterLineBounds = true };
        string legacy = ReadCommands((await pdf.RenderAsync(context)).Content);
        context.FormatOptions = null;
        string normal = ReadCommands((await pdf.RenderAsync(context)).Content);
        Assert.Equal(before, (await images.RenderAsync(context)).Content);
        Assert.False(Assert.IsType<LineLayoutContent>(extended.Content).Diagonal);
        foreach (var component in footer.Components.Append(layout.Pages[0].Bands.SelectMany(band => band.Components).Single(item => item.SourceName == "BodyRule")))
        {
            var bounds = component.Bounds;
            AssertEndpoint(normal, bounds, bounds.Width == 0 ? bounds.Bottom : bounds.Top);
            AssertEndpoint(legacy, bounds, bounds.Width == 0 || component == extended ? bounds.Bottom : bounds.Top);
        }
    }

    /// <summary>只读取测试生成的单页矢量 PDF，不依赖外部工具、字体或业务模板。</summary>
    /// <param name="pdf">本用例生成的 PDF 字节。</param>
    /// <returns>首个页面解压后的绘图指令。</returns>
    private static string ReadCommands(byte[] pdf)
    {
        string body = Encoding.Latin1.GetString(pdf);
        string page = Regex.Match(body, @"/Contents (\d+) 0 R").Groups[1].Value;
        var header = Regex.Match(body, $@"\n{page} 0 obj\s*<<[^>]*?/FlateDecode[^>]*?>>\s*stream\r?\n");
        Assert.True(header.Success);
        using var source = new MemoryStream(pdf) { Position = header.Index + header.Length };
        using var compressed = new ZLibStream(source, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed, Encoding.Latin1);
        return reader.ReadToEnd();
    }

    /// <summary>按组件物理起点匹配独立的移笔与画线指令，核对终点。允许矢量坐标的浮点舍入。</summary>
    /// <param name="commands">已经解压的页面内容。</param>
    /// <param name="bounds">本条线的准备外框。</param>
    /// <param name="endY">期望终点的页面毫米纵坐标。</param>
    private static void AssertEndpoint(string commands, LayoutRectangle bounds, double endY)
    {
        var matches = Regex.Matches(commands, @"([\d.]+) ([\d.]+) m\s+([\d.]+) ([\d.]+) l\b");
        double[] expected = [bounds.Left, bounds.Top, bounds.Right, endY];
        Assert.Contains(matches.Cast<Match>(), path => expected.Select((mm, i) =>
            Math.Abs(double.Parse(path.Groups[i + 1].Value, CultureInfo.InvariantCulture)
                - LayoutUnitConverter.MillimetersToPoints(mm)) < .01).All(near => near));
    }
}
