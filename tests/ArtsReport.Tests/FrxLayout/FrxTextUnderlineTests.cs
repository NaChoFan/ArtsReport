using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>核对普通文字的下划线与字重、行内空格和显式换行相互独立。</summary>
public sealed class FrxTextUnderlineTests
{
    /// <summary>单独下划线、粗体组合和无下划线对照组经过保存及重排后保持原样。</summary>
    /// <param name="format">中间保存格式。</param>
    /// <returns>完成模板往返及布局断言的任务。</returns>
    [Theory]
    [InlineData(TemplateFormat.Frx)]
    [InlineData(TemplateFormat.Json)]
    [InlineData(TemplateFormat.Xml)]
    public async Task FontFlagsSurviveRoundTripAndLayout(TemplateFormat format)
    {
        var report = await LoadAsync();
        IReportTemplateSerializer serializer = format switch
        {
            TemplateFormat.Json => new JsonReportTemplateSerializer(),
            TemplateFormat.Xml => new XmlReportTemplateSerializer(),
            _ => new FrxReportTemplateSerializer(),
        };
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new());
        var items = layout.Pages.Single().Bands.Single().Components;
        var lines = items.Select(item => Assert.IsType<TextLayoutContent>(item.Content)).ToArray();
        Assert.Equal([true, true, false], lines.Select(line => line.Underline));
        Assert.Equal([true, false, true], items.Select(item => item.Bold));
        Assert.Equal([true, true, false], lines.Select(line => line.WordWrap));
        Assert.Equal("AA  BB\n\nM", lines[1].Text);
        Assert.Equal("#0000FF", items[0].Foreground);
        Assert.Equal(14, items[0].FontSize);
    }

    /// <summary>只切换准备页的下划线，比较窄标题的蓝色像素差，验证线段居中、跨过空格且不铺满外框。</summary>
    /// <returns>完成两次位图输出和像素对照的任务。</returns>
    [Fact]
    public async Task SkiaDrawsOneContinuousLineAcrossTheCenteredHeading()
    {
        var layout = await new ReportLayoutEngine().LayoutAsync(await LoadAsync(), new());
        var heading = layout.Pages[0].Bands[0].Components[0];
        var text = Assert.IsType<TextLayoutContent>(heading.Content);
        var exporter = new PngReportExporter();
        using var marked = SKBitmap.Decode((await exporter.RenderAsync(new() { LayoutDocument = layout })).Content);
        text.Underline = false;
        using var plain = SKBitmap.Decode((await exporter.RenderAsync(new() { LayoutDocument = layout })).Content);
        float width = SkiaShapedTextLine.MeasureWidth(text.Text, heading, 14 * 96f / 72);
        double center = LayoutUnitConverter.MillimetersToPixels(heading.Bounds.Left + heading.Bounds.Width / 2);
        var changed = marked.Pixels.Zip(plain.Pixels).Select((pair, i) => (pair, X: i % marked.Width, Y: i / marked.Width))
            .Where(pixel => pixel.pair.First != pixel.pair.Second).ToArray();
        Assert.NotEmpty(changed);
        Assert.All(changed, pixel => Assert.Equal(255, pixel.pair.First.Blue));
        Assert.InRange(changed.Max(p => p.Y) - changed.Min(p => p.Y), 0, 2);
        Assert.InRange(Math.Abs(changed.Min(p => p.X) - (center - width / 2)), 0, 1);
        Assert.InRange(Math.Abs(changed.Select(p => p.X).Distinct().Count() - width), 0, 2);
    }

    /// <summary>直接检查单页 PDF 内容流。标题一条、多行两条，空行和仅粗体的文字没有线段。</summary>
    /// <param name="subset">是否通过字体子集收集阶段。</param>
    /// <returns>完成矢量 PDF 导出和笔画数量检查的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PdfStrokesOnlyNonEmptyUnderlinedLines(bool subset)
    {
        var layout = await new ReportLayoutEngine().LayoutAsync(await LoadAsync(), new());
        byte[] pdf = (await new PdfReportExporter().RenderAsync(new()
        {
            LayoutDocument = layout, FormatOptions = new PdfExportOptions { SubsetFonts = subset },
        })).Content;
        string body = Encoding.Latin1.GetString(pdf);
        string page = Regex.Match(body, @"/Contents (\d+) 0 R").Groups[1].Value;
        var header = Regex.Match(body, $@"\n{page} 0 obj\s*<<[^>]*?/FlateDecode[^>]*?>>\s*stream\r?\n");
        Assert.True(header.Success);
        using var source = new MemoryStream(pdf) { Position = header.Index + header.Length };
        using var stream = new ZLibStream(source, CompressionMode.Decompress);
        using var reader = new StreamReader(stream, Encoding.Latin1);
        string commands = await reader.ReadToEndAsync();
        Assert.Equal(3, Regex.Matches(commands, @"[\d.]+ ([\d.]+) m\s+[\d.]+ \1 l\s+S\b").Count);
    }

    /// <summary>以严格模式读取不含脚本、边框或其他线段的单页合成样例。</summary>
    /// <returns>保留原生字体和颜色的模板模型。</returns>
    private static async Task<ReportDocument> LoadAsync()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "text-underline.frx"));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
}
