using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>验证普通文本和RTF原生字符Run共用合并区域边框，不能复制内容或破坏富文本格式。</summary>
public sealed class XlsxTextMergedBorderTests
{
    /// <summary>其他对象切分网格时，文本仍合并为完整区域，边框只沿区域外沿，RTF加粗Run保留。</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task TextRegionKeepsPerimeterAndOneNativeValue(bool rich, bool partial)
    {
        ReportBorderLines lines = partial ? ReportBorderLines.Left | ReportBorderLines.Bottom : ReportBorderLines.All;
        LayoutComponent text = new() { Bounds = new(0, 0, 60, 24), BorderLines = lines, BorderColor = "#FF0000", BorderWidth = 2,
            Content = rich ? new RichTextLayoutContent { Content = "{\\rtf1\\ansi A\\b B\\b0}", IsRtf = true, ConvertRichText = true }
                : new TextLayoutContent { Text = "AB", WordWrap = true } };
        // 右侧表格切分纵向网格，下方形状切分横向网格；均不与文字面积重叠，不能转成Drawing绕过单元格。
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 100, Height = 60, Bands = [new() { Components =
            [text, new() { Bounds = new(60, 0, 20, 24), Content = new TableLayoutContent { Rows =
                [new() { Height = 8, Cells = [new() { Text = "G1" }] }, new() { Height = 8, Cells = [new() { Text = "G2" }] }, new() { Height = 8, Cells = [new() { Text = "G3" }] }] } },
             new() { Bounds = new(20, 30, 20, 8), Content = new ShapeLayoutContent() }] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream sheetStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XDocument sheet = XDocument.Load(sheetStream);
        Assert.Contains(sheet.Descendants(s + "mergeCell"), item => (string?)item.Attribute("ref") == "A1:C3");
        var cells = sheet.Descendants(s + "c").ToDictionary(cell => (string)cell.Attribute("r")!);
        var anchor = cells["A1"];
        Assert.Equal("AB", string.Concat(anchor.Descendants(s + "t").Select(item => item.Value)));
        if (rich)
        {
            XElement[] runs = anchor.Descendants(s + "r").ToArray();
            Assert.Equal(2, runs.Length);
            Assert.Null(runs[0].Element(s + "rPr")?.Element(s + "b"));
            Assert.NotNull(runs[1].Element(s + "rPr")?.Element(s + "b"));
        }
        using Stream styleStream = archive.GetEntry("xl/styles.xml")!.Open();
        var styles = XDocument.Load(styleStream).Root!;
        var formats = styles.Element(s + "cellXfs")!.Elements().ToArray();
        var borders = styles.Element(s + "borders")!.Elements().ToArray();
        foreach (string reference in new[] { "A1", "B1", "C1", "A2", "C2", "A3", "B3", "C3" })
        {
            Assert.True(cells.TryGetValue(reference, out var cell), $"文本区域外沿缺少{reference}。");
            if (reference != "A1") Assert.All(cell!.Descendants(s + "t"), item => Assert.Empty(item.Value));
            var border = borders[int.Parse((string)formats[int.Parse((string)cell!.Attribute("s")!)].Attribute("borderId")!)];
            foreach (var edge in new[] { ("left", ReportBorderLines.Left, reference[0] == 'A'), ("right", ReportBorderLines.Right, reference[0] == 'C'),
                ("top", ReportBorderLines.Top, reference[1] == '1'), ("bottom", ReportBorderLines.Bottom, reference[1] == '3') })
            {
                var side = border.Element(s + edge.Item1)!;
                if (edge.Item3 && lines.HasFlag(edge.Item2))
                {
                    Assert.Equal("medium", (string?)side.Attribute("style"));
                    Assert.Equal("FFFF0000", (string?)side.Element(s + "color")?.Attribute("rgb"));
                }
                else Assert.Null(side.Attribute("style"));
            }
        }
        Assert.False(cells.ContainsKey("B2"), "文本内部不需要额外边框空格。");
    }
}
