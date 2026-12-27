using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>验证原生ODS字符样式继承、非法几何拒绝及稀疏网格输出，不接受可打开但语义错误的包。</summary>
public sealed class OdsNativeValueBoundaryTests
{
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

    /// <summary>RTF未声明的字符族、字号和颜色必须继承单元格，不得被导出器默认Arial/10pt/黑色遮蔽。</summary>
    [Fact]
    public async Task RichTextUnsetFontFieldsInheritCellStyle()
    {
        var result = await ExportAsync(new() { Width = 80, Height = 100, Bands = [new() { Components = [new()
        { Bounds = new(0, 0, 40, 16), FontFamily = "Courier New", FontSize = 14, Foreground = "#123456",
            Content = new RichTextLayoutContent { IsRtf = true, Content = "ignored-full-original", MeasuredLines = [new()
            { Height = 8, Runs = [new() { Text = "当前页", Background = "#FFFF00" }, new() { Text = "大字", FontSize = 18, Bold = true }] }] } }] }] });
        XDocument content = ReadContent(result.Content);
        var styles = content.Descendants(Style + "style").ToDictionary(element => element.Attribute(Style + "name")!.Value);
        XElement span = content.Descendants(Text + "span").Single(element => element.Value == "当前页");
        XElement font = styles[span.Attribute(Text + "style-name")!.Value].Element(Style + "text-properties")!;
        Assert.Null(font.Attribute(Fo + "font-family")); Assert.Null(font.Attribute(Fo + "font-size")); Assert.Null(font.Attribute(Fo + "color"));
        Assert.Equal("#FFFF00", font.Attribute(Fo + "background-color")?.Value);
        XElement other = content.Descendants(Text + "span").Single(element => element.Value == "大字");
        Assert.Equal("18pt", styles[other.Attribute(Text + "style-name")!.Value].Element(Style + "text-properties")?.Attribute(Fo + "font-size")?.Value);
        Assert.DoesNotContain("ignored-full-original", content.ToString());
    }

    /// <summary>未知或非有限纸张不能写成NaN/Infinity尺寸或悄悄替换为A4；零仍用于旧空布局的默认纸张。</summary>
    /// <param name="width">无效宽度或合法宽度。</param>
    /// <param name="height">无效高度或合法高度。</param>
    [Theory]
    [InlineData(double.NaN, 100)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(-1, 100)]
    [InlineData(80, double.NegativeInfinity)]
    public async Task InvalidPhysicalPageDimensionsFailBeforeOutput(double width, double height)
    {
        await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(new() { Width = width, Height = height }));
    }

    /// <summary>大段相同空白行列以ODF重复数保存，不按空白矩形面积创建单元格或复制业务值。</summary>
    [Fact]
    public async Task SparseBlankGridUsesNativeRepetition()
    {
        var result = await ExportAsync(new() { Width = 1100, Height = 1100, Bands = [new() { Components = [new()
        { Bounds = new(1000, 1000, 10, 10), Content = new TextLayoutContent { Text = "末格" } }] }] });
        XDocument content = ReadContent(result.Content);
        Assert.Contains(content.Descendants(Table + "table-column"), column => column.Attribute(Table + "number-columns-repeated")?.Value == "10");
        Assert.Contains(content.Descendants(Table + "table-row"), row => row.Attribute(Table + "number-rows-repeated")?.Value == "10");
        Assert.Equal("末格", content.Descendants(Text + "p").Single().Value);
        Assert.InRange(result.Content.Length, 1, 10000);
    }

    /// <summary>无法识别的内容必须明确拒绝，不生成空白的“成功”工作簿。</summary>
    [Fact]
    public async Task UnknownPreparedContentIsNotSilentlyDropped()
    {
        var error = await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(new() { Width = 80, Height = 100,
            Bands = [new() { Components = [new() { Bounds = new(0, 0, 20, 8), Content = new object() }] }] }));
        Assert.Contains("Object", error.Message);
    }

    /// <summary>通过默认工厂执行本轮正式ODS渲染器。</summary>
    /// <param name="page">合成页面。</param>
    /// <returns>真实原生包。</returns>
    private static Task<RenderResult> ExportAsync(ReportLayoutPage page) =>
        ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { Format = RenderFormat.Ods, LayoutDocument = new() { Pages = [page] } });

    /// <summary>读取实际ZIP内容部件。</summary>
    /// <param name="bytes">原生产物。</param>
    /// <returns>工作簿内容XML。</returns>
    private static XDocument ReadContent(byte[] bytes)
    {
        using ZipArchive zip = new(new MemoryStream(bytes)); using Stream xml = zip.GetEntry("content.xml")!.Open(); return XDocument.Load(xml);
    }
}
