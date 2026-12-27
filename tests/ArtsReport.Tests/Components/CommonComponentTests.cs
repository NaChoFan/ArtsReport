using System.Text;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>包含形状、直线、复选框和富文本常用组件的全链路回归测试。</summary>
public sealed class CommonComponentTests
{
    /// <summary>验证常用组件可完成 JSON/XML 模板往返。</summary>
    [Theory]
    [InlineData("common.artsreport.json")]
    [InlineData("common.artsreport.xml")]
    public async Task CommonComponentsCanRoundTripTemplates(string fileName)
    {
        ReportTemplateService service = new();
        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, CreateReport());
        stream.Position = 0;
        ReportDocument result = await service.LoadAsync(stream, fileName);

        IReadOnlyList<ReportComponent> components = result.Pages[0].Bands[0].Components;
        Assert.IsType<ShapeObject>(components[0]);
        LineObject line = Assert.IsType<LineObject>(components[1]);
        Assert.True(line.Diagonal);
        Assert.True(line.Reverse);
        Assert.Equal(LineCapStyle.Circle, line.StartCap.Style);
        Assert.Equal(6, line.StartCap.Width);
        Assert.Equal(7, line.StartCap.Height);
        Assert.Equal(LineCapStyle.Arrow, line.EndCap.Style);
        Assert.Equal(8, line.EndCap.Width);
        Assert.Equal(10, line.EndCap.Height);
        Assert.Equal([4d, 2d], line.DashPattern);
        CheckBoxObject checkBox = Assert.IsType<CheckBoxObject>(components[2]);
        Assert.Equal("[Fields.Enabled]", checkBox.Expression);
        Assert.Equal(CheckBoxCheckedSymbol.Cross, checkBox.CheckedSymbol);
        Assert.Equal(CheckBoxUncheckedSymbol.Minus, checkBox.UncheckedSymbol);
        Assert.Equal(1.5, checkBox.CheckWidthRatio, precision: 5);
        Assert.True(checkBox.Editable);
        Assert.True(Assert.IsType<RichTextObject>(components[3]).IsHtml);
    }

    /// <summary>验证 JSON 与 XML 模板都能保留 RTF 格式标记和原始控制字。</summary>
    [Theory]
    [InlineData("rich-rtf.artsreport.json")]
    [InlineData("rich-rtf.artsreport.xml")]
    public async Task RichTextRtfFormatCanRoundTripTemplates(string fileName)
    {
        ReportDocument report = CreateReport();
        RichTextObject source = Assert.IsType<RichTextObject>(report.Pages[0].Bands[0].Components[3]);
        source.Content = @"{\rtf1\ansi RTF \b body\b0}";
        source.IsHtml = false;
        source.IsRtf = true;
        ReportTemplateService service = new();
        await using MemoryStream stream = new();
        await service.SaveAsync(stream, fileName, report);
        stream.Position = 0;

        ReportDocument loaded = await service.LoadAsync(stream, fileName);
        RichTextObject result = Assert.IsType<RichTextObject>(loaded.Pages[0].Bands[0].Components[3]);
        Assert.True(result.IsRtf);
        Assert.False(result.IsHtml);
        Assert.Equal(source.Content, result.Content);
    }

    /// <summary>验证常用组件可参与表达式求值、HTML 安全输出和 PDF 矢量输出。</summary>
    [Fact]
    public async Task CommonComponentsRenderToHtmlAndPdf()
    {
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(CreateReport(), new ReportLayoutOptions
        {
            // FastReport 的 DataColumn 允许用非零数值表示 true；统一表达式入口也保持这一兼容语义。
            EvaluateExpression = (expression, _) => expression == "[Fields.Enabled]" ? 1 : null,
        });
        Assert.True(Assert.IsType<CheckBoxLayoutContent>(layout.Pages[0].Bands[0].Components[2].Content).IsChecked);

        RenderResult htmlResult = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(htmlResult.Content);
        Assert.Contains("<strong>安全富文本</strong>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("☒", html, StringComparison.Ordinal);

        RenderResult pdfResult = await new PdfReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Pdf });
        Assert.StartsWith("%PDF-1.", Encoding.ASCII.GetString(pdfResult.Content, 0, 8), StringComparison.Ordinal);
        Assert.True(pdfResult.Content.Length > 1_000);
    }

    private static ReportDocument CreateReport() => new()
    {
        Pages = [new ReportPage { Bands = [new ReportBand
        {
            Height = 40,
            Components =
            [
                new ShapeObject { Name = "Shape1", Width = 30, Height = 15, Kind = ShapeKind.RoundedRectangle, FillColor = "#ddeeff", StrokeColor = "#224488" },
                new LineObject
                {
                    Name = "Line1",
                    Left = 35,
                    Width = 25,
                    Height = 10,
                    Diagonal = true,
                    Reverse = true,
                    Color = "#cc0000",
                    StrokeWidth = 2,
                    StartCap = new LineCapSettings { Style = LineCapStyle.Circle, Width = 6, Height = 7 },
                    EndCap = new LineCapSettings { Style = LineCapStyle.Arrow, Width = 8, Height = 10 },
                    DashPattern = [4, 2],
                },
                new CheckBoxObject { Name = "Check1", Left = 65, Width = 40, Height = 8, Expression = "[Fields.Enabled]", Text = "已启用", CheckedSymbol = CheckBoxCheckedSymbol.Cross, UncheckedSymbol = CheckBoxUncheckedSymbol.Minus, CheckWidthRatio = 1.5, Editable = true },
                new RichTextObject { Name = "Rich1", Left = 110, Width = 70, Height = 20, Content = "<strong>安全富文本</strong><script>alert(1)</script>", IsHtml = true },
            ],
        }] }],
    };
}
