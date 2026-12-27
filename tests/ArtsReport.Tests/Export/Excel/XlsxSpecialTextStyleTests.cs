using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>验证复选框和分格文字在原生Excel单元格中保留组件样式及合并外沿。</summary>
public sealed class XlsxSpecialTextStyleTests
{
    /// <summary>交错对象切分网格后，字符或复选框内容唯一，字体底色不丢失，边框只在外沿。</summary>
    [Theory]
    [InlineData(0, ReportBorderLines.All)]
    [InlineData(0, ReportBorderLines.Left | ReportBorderLines.Bottom)]
    [InlineData(0, ReportBorderLines.Top | ReportBorderLines.Right)]
    [InlineData(0, ReportBorderLines.None)]
    [InlineData(1, ReportBorderLines.All)]
    [InlineData(1, ReportBorderLines.Left | ReportBorderLines.Bottom)]
    [InlineData(1, ReportBorderLines.Top | ReportBorderLines.Right)]
    [InlineData(1, ReportBorderLines.None)]
    [InlineData(2, ReportBorderLines.All)]
    [InlineData(2, ReportBorderLines.Left | ReportBorderLines.Bottom)]
    [InlineData(2, ReportBorderLines.Top | ReportBorderLines.Right)]
    [InlineData(2, ReportBorderLines.None)]
    public async Task SpecialTextKeepsNativeStyleAndPerimeter(int kind, ReportBorderLines componentLines)
    {
        bool cellular = kind == 2;
        object content = cellular
            ? new TextLayoutContent { IsCellular = true, Text = "A", Cells = [new() { Bounds = new(0, 0, 60, 24), Text = "A" }, new() { Bounds = new(0, 30, 60, 24), Text = "" }] }
            : new CheckBoxLayoutContent { IsChecked = kind == 0, Text = "审核" };
        string expectedText = cellular ? "A" : kind == 0 ? "☑ 审核" : "☐ 审核";
        LayoutComponent component = new()
        {
            Bounds = new(0, 0, 60, cellular ? 54 : 24), Content = content,
            FontFamily = "Arial", FontSize = 14, Bold = true, Italic = true, Foreground = "#0000FF", Background = "#FFFF00",
            BorderLines = componentLines, BorderColor = "#FF0000", BorderWidth = 2,
        };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 100, Height = 80, Bands = [new() { Components =
            [component, new() { Bounds = new(60, 0, 20, 24), Content = new TableLayoutContent { Rows =
                [new() { Height = 8, Cells = [new() { Text = "G1" }] }, new() { Height = 8, Cells = [new() { Text = "G2" }] }, new() { Height = 8, Cells = [new() { Text = "G3" }] }] } },
             new() { Bounds = new(20, 60, 20, 8), Content = new ShapeLayoutContent() }] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream sheetStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XDocument sheet = XDocument.Load(sheetStream);
        using Stream styleStream = archive.GetEntry("xl/styles.xml")!.Open();
        XElement styles = XDocument.Load(styleStream).Root!;
        XElement[] formats = styles.Element(s + "cellXfs")!.Elements().ToArray();
        XElement[] borders = styles.Element(s + "borders")!.Elements().ToArray();
        XElement[] fonts = styles.Element(s + "fonts")!.Elements().ToArray();
        XElement[] fills = styles.Element(s + "fills")!.Elements().ToArray();
        var cells = sheet.Descendants(s + "c").ToDictionary(cell => (string)cell.Attribute("r")!);
        Assert.Contains(sheet.Descendants(s + "mergeCell"), merge => (string?)merge.Attribute("ref") == "A1:C3");
        Assert.Equal(expectedText, string.Concat(cells["A1"].Descendants(s + "t").Select(text => text.Value)));
        Assert.Single(sheet.Descendants(s + "c"), cell => string.Concat(cell.Descendants(s + "t").Select(text => text.Value)) == expectedText);
        ReportBorderLines effectiveLines = cellular ? ReportBorderLines.All : componentLines;
        string[] perimeter = effectiveLines == ReportBorderLines.None ? ["A1"] : ["A1", "B1", "C1", "A2", "C2", "A3", "B3", "C3"];
        foreach (string reference in perimeter)
        {
            Assert.True(cells.TryGetValue(reference, out var cell), $"合并区域缺少外围格{reference}。");
            XElement format = formats[int.Parse((string)cell!.Attribute("s")!)];
            XElement font = fonts[int.Parse((string)format.Attribute("fontId")!)];
            Assert.Equal("Arial", (string?)font.Element(s + "name")?.Attribute("val"));
            Assert.Equal("14", (string?)font.Element(s + "sz")?.Attribute("val"));
            Assert.Equal("FF0000FF", (string?)font.Element(s + "color")?.Attribute("rgb"));
            Assert.NotNull(font.Element(s + "b"));
            Assert.NotNull(font.Element(s + "i"));
            XElement fill = fills[int.Parse((string)format.Attribute("fillId")!)];
            Assert.Equal("FFFFFF00", (string?)fill.Descendants(s + "fgColor").Single().Attribute("rgb"));
            if (cellular)
            {
                Assert.Equal("center", (string?)format.Element(s + "alignment")?.Attribute("horizontal"));
                Assert.Equal("center", (string?)format.Element(s + "alignment")?.Attribute("vertical"));
            }
            XElement border = borders[int.Parse((string)format.Attribute("borderId")!)];
            foreach (var edge in new[] { ("left", ReportBorderLines.Left, reference[0] == 'A'), ("right", ReportBorderLines.Right, reference[0] == 'C'),
                ("top", ReportBorderLines.Top, reference[1] == '1'), ("bottom", ReportBorderLines.Bottom, reference[1] == '3') })
            {
                XElement side = border.Element(s + edge.Item1)!;
                if (edge.Item3 && effectiveLines.HasFlag(edge.Item2))
                {
                    Assert.Equal("medium", (string?)side.Attribute("style"));
                    Assert.Equal("FFFF0000", (string?)side.Element(s + "color")?.Attribute("rgb"));
                }
                else Assert.Null(side.Attribute("style"));
            }
        }
        Assert.False(cells.ContainsKey("B2"));
        if (cellular)
        {
            Assert.Contains(sheet.Descendants(s + "mergeCell"), merge => (string?)merge.Attribute("ref") == "A5:C5");
            Assert.All(new[] { "A5", "B5", "C5" }, reference =>
            {
                Assert.True(cells.ContainsKey(reference));
                Assert.All(cells[reference].Descendants(s + "t"), text => Assert.Empty(text.Value));
                XElement format = formats[int.Parse((string)cells[reference].Attribute("s")!)];
                XElement border = borders[int.Parse((string)format.Attribute("borderId")!)];
                Assert.Equal("medium", (string?)border.Element(s + "top")?.Attribute("style"));
                Assert.Equal("medium", (string?)border.Element(s + "bottom")?.Attribute("style"));
            });
        }
    }
}
