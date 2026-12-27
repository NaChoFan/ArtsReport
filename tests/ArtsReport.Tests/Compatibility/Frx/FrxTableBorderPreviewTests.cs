using ArtsReport.Tests.Export.Excel;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Core;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>验证固定FRX表格的边框覆盖和继承在HTML预览及原生Excel单元格中一致保留。</summary>
public sealed class FrxTableBorderPreviewTests
{
    /// <summary>表格容器不能叠加组件外框，单元格显式无框必须连外沿也保持无框。</summary>
    [Fact]
    public async Task HtmlTableContainerDoesNotOverrideBorderlessCells()
    {
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 8,
            Components = [new TableObject { Width = 40, Height = 8, BorderLines = ReportBorderLines.All, BorderColor = "#0000FF", BorderWidth = 2,
                Rows = [new() { Height = 8, Cells = [new() { Text = "无外沿", BorderLines = ReportBorderLines.None }] }] }] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(output.Content);
        Match container = Regex.Match(html, "<div class=\"report-component table-object\"(?<attributes>[^>]*)>");
        Assert.True(container.Success);
        Assert.DoesNotContain("border-", container.Groups["attributes"].Value);
        Match cell = Regex.Match(html, "<td(?<attributes>[^>]*)>无外沿</td>");
        Assert.True(cell.Success);
        foreach (string side in new[] { "left", "top", "right", "bottom" }) Assert.Contains($"border-{side}:none", cell.Groups["attributes"].Value);
    }

    /// <summary>直接/往返模板均保留红色上下边、显式无框、1.5宽度继承蓝框，不能默认为灰框/黑框。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CellBorderOverridesReachHtmlAndExcel(bool roundTrip)
    {
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-table-cell-borders.frx"));
        var report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        var cells = Regex.Matches(Encoding.UTF8.GetString(html.Content), "<td(?<attributes>[^>]*)>(?<text>.*?)</td>", RegexOptions.Singleline);
        Assert.Equal(3, cells.Count);
        string first = cells[0].Groups["attributes"].Value.ToLowerInvariant();
        Assert.Contains("border-top:2px solid #ff0000", first);
        Assert.Contains("border-bottom:2px solid #ff0000", first);
        Assert.Contains("border-left:none", first);
        Assert.Contains("border-right:none", first);
        foreach (string side in new[] { "left", "top", "right", "bottom" })
        {
            Assert.Contains($"border-{side}:none", cells[1].Groups["attributes"].Value);
            Assert.Contains($"border-{side}:1.5px solid #0000ff", cells[2].Groups["attributes"].Value.ToLowerInvariant());
        }
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using MemoryStream output = new(xlsx.Content);
        using ZipArchive archive = new(output, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream styleStream = archive.GetEntry("xl/styles.xml")!.Open();
        XElement styles = XDocument.Load(styleStream).Root!;
        XElement[] formats = styles.Element(s + "cellXfs")!.Elements().ToArray();
        XElement[] borders = styles.Element(s + "borders")!.Elements().ToArray();
        using Stream sheetStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XElement[] excelCells = XDocument.Load(sheetStream).Descendants(s + "c").Where(cell => cell.Descendants(s + "t").Any()).ToArray();
        Assert.Equal(3, excelCells.Length);
        Assert.Equal(new[] { "上下红框", "无框居中", "继承蓝框" }, excelCells.Select(cell => string.Concat(cell.Descendants(s + "t").Select(text => text.Value))));
        XElement[] actualBorders = excelCells.Select(cell => borders[int.Parse((string)formats[int.Parse((string)cell.Attribute("s")!)].Attribute("borderId")!)]).ToArray();
        foreach (string side in new[] { "left", "right", "top", "bottom" })
        {
            var firstEdge = actualBorders[0].Element(s + side)!;
            if (side is "top" or "bottom") Assert.Equal("FFFF0000", (string?)firstEdge.Element(s + "color")?.Attribute("rgb"));
            else Assert.Null(firstEdge.Attribute("style"));
            Assert.Null(actualBorders[1].Element(s + side)!.Attribute("style"));
            var inherited = actualBorders[2].Element(s + side)!;
            Assert.Equal("FF0000FF", (string?)inherited.Element(s + "color")?.Attribute("rgb"));
            Assert.Equal("medium", (string?)inherited.Attribute("style"));
        }
    }
}
