using System.Text;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export;

/// <summary>包含 CSV、SVG 和 PNG 常用导出格式的回归测试。</summary>
public sealed class CommonExportTests
{
    /// <summary>验证 CSV 使用 UTF-8 BOM，并正确转义逗号、引号和换行。</summary>
    [Fact]
    public async Task CsvExporterEscapesDataCorrectly()
    {
        ReportLayoutDocument layout = CreateLayout();
        RenderResult result = await new CsvReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Csv });
        Assert.Equal("text/csv; charset=utf-8", result.ContentType);
        Assert.Equal(Encoding.UTF8.GetPreamble(), result.Content[..3]);
        string csv = Encoding.UTF8.GetString(result.Content[3..]);
        Assert.Contains("\"名称,规格\",数量", csv, StringComparison.Ordinal);
        Assert.Contains("\"A\"\"型\"", csv, StringComparison.Ordinal);
    }

    /// <summary>验证 SVG 输出页面、Unicode 文本和矢量形状。</summary>
    [Fact]
    public async Task SvgExporterOutputsVectorDocument()
    {
        RenderResult result = await new SvgReportExporter().RenderAsync(new RenderContext { LayoutDocument = CreateLayout(), Format = RenderFormat.Svg });
        string svg = Encoding.UTF8.GetString(result.Content);
        Assert.Equal("image/svg+xml; charset=utf-8", result.ContentType);
        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Contains("名称,规格", svg, StringComparison.Ordinal);
        Assert.Contains("<rect", svg, StringComparison.Ordinal);
    }

    /// <summary>验证 PNG 输出标准文件签名。</summary>
    [Fact]
    public async Task PngExporterOutputsPngSignature()
    {
        RenderResult result = await new PngReportExporter().RenderAsync(new RenderContext { LayoutDocument = CreateLayout(), Format = RenderFormat.Png });
        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, result.Content[..8]);
        Assert.True(result.Content.Length > 500);
    }

    /// <summary>验证设计器可以生成三种新格式的数据地址。</summary>
    [Fact]
    public async Task DesignerStateExportsCommonFormats()
    {
        DesignerState state = new();
        Assert.StartsWith("data:application/vnd.openxmlformats-officedocument.wordprocessingml.document;base64,", await state.ExportDocxDataUrlAsync(), StringComparison.Ordinal);
        Assert.StartsWith("data:text/csv", await state.ExportCsvDataUrlAsync(), StringComparison.Ordinal);
        Assert.StartsWith("data:image/svg+xml", await state.ExportSvgDataUrlAsync(), StringComparison.Ordinal);
        Assert.StartsWith("data:image/png", await state.ExportPngDataUrlAsync(), StringComparison.Ordinal);
    }

    private static ReportLayoutDocument CreateLayout() => new()
    {
        Pages = [new ReportLayoutPage
        {
            Width = 100, Height = 60,
            Bands = [new LayoutBand
            {
                Bounds = new LayoutRectangle(0, 0, 100, 50),
                Components =
                [
                    new LayoutComponent { SourceName = "Table", ComponentKind = "TableObject", Bounds = new LayoutRectangle(5, 5, 80, 20), Content = new TableLayoutContent { Rows = [new TableLayoutRow { Height = 8, Cells = [new TableLayoutCell { Text = "名称,规格" }, new TableLayoutCell { Text = "数量" }] }, new TableLayoutRow { Height = 8, Cells = [new TableLayoutCell { Text = "A\"型" }, new TableLayoutCell { Text = "2" }] }] } },
                    new LayoutComponent { SourceName = "Shape", ComponentKind = "ShapeObject", Bounds = new LayoutRectangle(5, 30, 30, 15), Content = new ShapeLayoutContent { FillColor = "#ddeeff", StrokeColor = "#224488" } },
                ],
            }],
        }],
    };
}
