using ArtsReport.Tests.Export.Excel;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Rendering;

/// <summary>验证HTML普通组件、表格及逐字符格的边线继承和非法宽度处理。</summary>
public sealed class HtmlCellularBorderTests
{
    /// <summary>固定FRX直接及保存重开后，独立字格颜色/线宽不因整体None而丢失，HTML和XLSX都消费原元数据。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FrxWithoutOuterBorderKeepsIndependentCellBorders(bool roundTrip)
    {
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-cellular-border.frx"));
        var report = await serializer.ReadAsync(input, new());
        if (roundTrip)
        {
            using MemoryStream saved = new();
            await serializer.WriteAsync(report, saved, new());
            saved.Position = 0;
            report = await serializer.ReadAsync(saved, new());
        }
        var component = Assert.IsType<CellularTextObject>(Assert.Single(Assert.Single(report.Pages[0].Bands).Components));
        Assert.Equal(ReportBorderLines.None, component.BorderLines);
        Assert.Equal("#FF0000", component.BorderColor, ignoreCase: true);
        Assert.Equal(2.5, component.BorderWidth);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        LayoutComponent placed = Assert.Single(Assert.Single(layout.Pages).Bands.SelectMany(band => band.Components));
        TextLayoutContent text = Assert.IsType<TextLayoutContent>(placed.Content);
        Assert.Equal(new[] { "A", "" }, text.Cells.Select(cell => cell.Text));
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        MatchCollection cells = Regex.Matches(html, "<span class=\"cellular-cell\" style=\"(?<style>[^\"]*)\">(?<text>.*?)</span>");
        Assert.Equal(2, cells.Count);
        Assert.All(cells.Cast<Match>(), cell => Assert.Contains("border:2.5px solid #ff0000;", cell.Groups["style"].Value.ToLowerInvariant()));
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using MemoryStream stream = new(xlsx.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream sheetStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XElement anchor = Assert.Single(XDocument.Load(sheetStream).Descendants(s + "c"), cell => cell.Descendants(s + "t").Any(value => value.Value == "A"));
        using Stream styleStream = archive.GetEntry("xl/styles.xml")!.Open();
        XElement styles = XDocument.Load(styleStream).Root!;
        XElement format = styles.Element(s + "cellXfs")!.Elements().ElementAt(int.Parse((string)anchor.Attribute("s")!));
        XElement border = styles.Element(s + "borders")!.Elements().ElementAt(int.Parse((string)format.Attribute("borderId")!));
        foreach (string side in new[] { "left", "top", "right", "bottom" })
        {
            Assert.Equal("thick", (string?)border.Element(s + side)?.Attribute("style"));
            Assert.Equal("FFFF0000", (string?)border.Element(s + side)?.Element(s + "color")?.Attribute("rgb"));
        }
    }

    /// <summary>分格字按组件边框色而非文字色画独立全框，线宽保持像素语义且非法值统一回退。</summary>
    [Theory]
    [InlineData(2.5, "2.5")]
    [InlineData(.125, "0.125")]
    [InlineData(0, "1")]
    [InlineData(-2, "1")]
    [InlineData(double.NaN, "1")]
    [InlineData(double.PositiveInfinity, "1")]
    [InlineData(double.NegativeInfinity, "1")]
    public async Task BorderWidthAndColorAreConsistent(double rawWidth, string expectedWidth)
    {
        LayoutComponent normal = Create(new TextLayoutContent { Text = "文字" }, "TextObject", rawWidth);
        LayoutComponent cellular = Create(new TextLayoutContent
        {
            IsCellular = true, Text = "A<&", Cells = [new() { Bounds = new(0, 0, 8, 8), Text = "A<&" }, new() { Bounds = new(10, 0, 8, 8), Text = "" }],
        }, "CellularTextObject", rawWidth);
        // 字格独立全框不取决于组件额外外框开关，不能以None取消逐字格阵。
        cellular.BorderLines = ReportBorderLines.None;
        LayoutComponent table = Create(new TableLayoutContent { Rows = [new() { Cells = [new() { Text = "格" }] }] }, "TableObject", rawWidth);
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 100, Height = 100, Bands = [new() { Components = [normal, cellular, table] }] }] };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Match normalStyle = Regex.Match(html, "class=\"report-component text-object\" style=\"(?<style>[^\"]*)\"");
        Match tableStyle = Regex.Match(html, "<td style=\"(?<style>[^\"]*)\">格</td>");
        Assert.True(normalStyle.Success);
        Assert.True(tableStyle.Success);
        foreach (Match style in new[] { normalStyle, tableStyle })
            foreach (string side in new[] { "left", "top", "right", "bottom" })
                Assert.Contains($"border-{side}:{expectedWidth}px solid #FF0000;", style.Groups["style"].Value, StringComparison.Ordinal);
        MatchCollection cells = Regex.Matches(html, "<span class=\"cellular-cell\" style=\"(?<style>[^\"]*)\">(?<text>.*?)</span>");
        Assert.Equal(2, cells.Count);
        Assert.Equal("A&lt;&amp;", cells[0].Groups["text"].Value);
        Assert.Empty(cells[1].Groups["text"].Value);
        foreach (Match cell in cells)
        {
            Assert.Contains($"border:{expectedWidth}px solid #FF0000;", cell.Groups["style"].Value, StringComparison.Ordinal);
            Assert.Contains("align-items:center;justify-content:center;", cell.Groups["style"].Value, StringComparison.Ordinal);
            Assert.DoesNotContain("currentColor", cell.Groups["style"].Value, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("NaNpx", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Infinitypx", html, StringComparison.Ordinal);
        Assert.Equal(rawWidth.ToString(CultureInfo.InvariantCulture), cellular.BorderWidth.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>构造红框蓝字的布局，确保框色不会错误继承文本色。</summary>
    private static LayoutComponent Create(object content, string kind, double width) => new()
    {
        Bounds = new(0, 0, 30, 10), ComponentKind = kind, Content = content,
        Foreground = "#0000FF", BorderColor = "#FF0000", BorderLines = ReportBorderLines.All, BorderWidth = width,
    };
}
