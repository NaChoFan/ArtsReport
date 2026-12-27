using ArtsReport.Export.Pdf;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Common;
using SkiaSharp;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>实际PDF导出使用文档级字体会话，而非仅证明孤立字体文件能被压缩。</summary>
public sealed class PdfFontSessionTests
{
    /// <summary>模拟粗体的字形编号和字距可能与常规体相同，嵌入子集不能丢失字重或重复加粗。</summary>
    /// <param name="family">分别覆盖常见的系统模拟粗体和独立粗体文件。</param>
    [Theory]
    [InlineData("SimSun")]
    [InlineData("Arial")]
    public void SubsetPreservesRequestedFontStyleOrUsesOriginal(string family)
    {
        using var face = SKTypeface.FromFamilyName(family, SKFontStyle.Bold) ?? SKTypeface.Default;
        using var font = new SKFont(face, 18);
        uint[] glyphs = [font.GetGlyph('H')];
        using var session = new PdfFontSession();
        Assert.Null(session.Resolve(face, "H", glyphs));
        session.Build();
        var resolved = session.Resolve(face, "H", glyphs) ?? face;
        using var expected = face.FontStyle;
        using var actual = resolved.FontStyle;
        Assert.Equal((expected.Weight, expected.Width, expected.Slant), (actual.Weight, actual.Width, actual.Slant));
    }

    /// <summary>故意提供不等价字体，验证保护路径真实使用原绘制像素，而非放宽字形/字距比较。</summary>
    [Fact]
    public void NonEquivalentSubsetUsesOriginalPixels()
    {
        using SKTypeface wrong = SKTypeface.FromFamilyName("Courier New");
        var resolver = new WrongTypeface(wrong);
        SKColor[] Draw(ISkiaTextTypefaceResolver? fonts)
        {
            using SKBitmap bitmap = new(300, 60); using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White);
            using var line = SkiaShapedTextLine.Create("Invoice AV مرحبا", new() { FontFamily = "Segoe UI" }, 14, SKColors.Black);
            line.Draw(canvas, 3, 25, fonts); canvas.Flush(); return bitmap.Pixels;
        }
        Assert.Equal(Draw(null), Draw(resolver)); Assert.True(resolver.Rejected);
    }

    /// <summary>真实系统回退字体可以拒绝子集；导出必须继续保持混合Unicode支持。</summary>
    [Fact]
    public async Task MixedFallbackFontsDoNotLosePdfSupport()
    {
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 150, Height = 80, Bands = [new() { Components =
            [new() { Bounds = new(4, 4, 140, 20), FontFamily = "Missing Font Family", FontSize = 14,
                Content = new TextLayoutContent { Text = "Invoice 发票 😀 مرحبا" } }] }] }] };
        Assert.True((await new PdfReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content.AsSpan().StartsWith("%PDF-"u8));
    }
    private const string Template = """
        {"name":"挂号联调","dataSources":[{"name":"Rows","kind":"Object"}],"pages":[{"settings":{"width":80,"height":100,"leftMargin":4,"rightMargin":4,"topMargin":4,"bottomMargin":4},"bands":[{"name":"Data","kind":"Data","dataSourceName":"Rows","height":10,"components":[{"$type":"text","name":"Text","fontFamily":"Microsoft YaHei","width":70,"height":8,"expression":"[Fields.Name]"}]}]}]}
        """;

    /// <summary>单次准备后开关子集只影响PDF字体，不重投影业务数据或执行第二次准备。</summary>
    [Fact]
    public async Task PreparedPdfSubsetsWithoutPreparingAgain()
    {
        using Report report = new(); await report.LoadContentAsync(Template, "report.json");
        int projected = 0, prepared = 0;
        report.RegisterData("Rows", new[] { "挂号凭证 0007", "金额12.50 合成门诊" }, value =>
        { projected++; return new Dictionary<string, object?> { ["Name"] = value }; });
        report.StartReport += (_, _) => prepared++;
        var snapshot = await report.PrepareAsync();
        byte[] original = (await report.RenderPreparedAsync(RenderFormat.Pdf, new PdfExportOptions { SubsetFonts = false }, CancellationToken.None)).Content;
        byte[] subset = (await report.RenderPreparedAsync(RenderFormat.Pdf, new PdfExportOptions(), CancellationToken.None)).Content;
        Assert.Equal(2, projected); Assert.Equal(1, prepared); Assert.Same(snapshot, report.PreparedPages);
        Assert.True(subset.AsSpan().StartsWith("%PDF-"u8));
        if (OperatingSystem.IsWindows()) { Assert.True(subset.Length < original.Length / 4); Assert.True(subset.Length < 512 * 1024); }
    }

    /// <summary>并行导出共享字体族但不同文字，不允许跨报表收集/释放字体导致缺字或句柄异常。</summary>
    [Fact]
    public async Task ConcurrentDocumentsHaveIndependentFontLifetimes()
    {
        byte[][] results = await Task.WhenAll(Enumerable.Range(0, 4).Select(index => Task.Run(async () =>
        {
            using Report report = new(); await report.LoadContentAsync(Template, "report.json");
            report.RegisterJsonData("Rows", index % 2 == 0 ? "[{\"Name\":\"挂号凭证甲 0007\"}]" : "[{\"Name\":\"合成门诊乙 金额12.50\"}]");
            return (await report.RenderAsync(RenderFormat.Pdf)).Content;
        })));
        Assert.All(results, bytes => Assert.True(bytes.AsSpan().StartsWith("%PDF-"u8)));
    }

    /// <summary>RTF、表格与子报表沿同一会话收集字体，不能只优化顶层文本。</summary>
    [Fact]
    public async Task NestedRichTextAndTableCanBeExportedWithSubsets()
    {
        LayoutComponent table = new() { Bounds = new(4, 30, 70, 12), FontFamily = "Microsoft YaHei", FontSize = 10,
            Content = new TableLayoutContent { ColumnWidths = [35, 35], Rows = [new() { Height = 12, Cells = [new() { Text = "合成挂号" }, new() { Text = "12.50" }] }] } };
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 80, Height = 100, Bands = [new() { Components =
            [new() { Bounds = new(4, 4, 70, 20), FontFamily = "Microsoft YaHei", FontSize = 10,
                Content = new RichTextLayoutContent { Content = "{\\rtf1\\ansi RTF \\b office\\b0}", IsRtf = true, ConvertRichText = true } },
             new() { Bounds = new(0, 0, 80, 100), Content = new SubreportLayoutContent { ExpandedComponents = [table] } }] }] }] };
        var renderer = new PdfReportExporter();
        var result = await renderer.RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.True(result.Content.AsSpan().StartsWith("%PDF-"u8));
    }

    private sealed class WrongTypeface(SKTypeface face) : ISkiaTextTypefaceResolver
    {
        public bool IsCollecting => false;
        internal bool Rejected { get; private set; }
        public SKTypeface? Resolve(SKTypeface original, string text, uint[] glyphs) => face;
        public void Reject(SKTypeface original) { Rejected = true; }
    }
}
