using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>验证原生Excel合并区域的外围边框分布，内容不能因补齐边缘单元格而重复。</summary>
public sealed class XlsxMergedBorderTests
{
    /// <summary>跨三行三列的合并格须在每条外围边上落入样式，内部不产生额外边线。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    public async Task MergedRegionWritesOnlyItsRequestedPerimeterEdges(int flags)
    {
        ReportBorderLines requested = (ReportBorderLines)flags;
        TableLayoutContent table = new() { ColumnWidths = [20, 20, 20], Rows =
            [new() { Height = 8, Cells = [new() { Text = "合并", RowSpan = 3, ColumnSpan = 3,
                BorderLines = requested, BorderColor = "#FF0000", BorderWidth = 2 }] }, new() { Height = 8 }, new() { Height = 8 }] };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 100, Height = 60, Bands = [new()
            { Components = [new() { Bounds = new(0, 0, 60, 24), Content = table }] }] }] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using Stream sheetStream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XDocument sheet = XDocument.Load(sheetStream);
        Assert.Equal("A1:C3", (string?)Assert.Single(sheet.Descendants(s + "mergeCell")).Attribute("ref"));
        using Stream styleStream = archive.GetEntry("xl/styles.xml")!.Open();
        XElement styles = XDocument.Load(styleStream).Root!;
        XElement[] formats = styles.Element(s + "cellXfs")!.Elements().ToArray();
        XElement[] borders = styles.Element(s + "borders")!.Elements().ToArray();
        var cells = sheet.Descendants(s + "c").ToDictionary(cell => (string)cell.Attribute("r")!);
        Assert.Equal(new[] { "合并" }, cells.Values.SelectMany(cell => cell.Descendants(s + "t")).Select(text => text.Value).Where(text => text.Length > 0));
        foreach (string reference in new[] { "A1", "B1", "C1", "A2", "C2", "A3", "B3", "C3" })
        {
            Assert.True(cells.TryGetValue(reference, out var cell), $"合并外沿缺少{reference}样式。");
            XElement border = borders[int.Parse((string)formats[int.Parse((string?)cell!.Attribute("s") ?? "0")].Attribute("borderId")!)];
            foreach (var edge in new[] { ("left", ReportBorderLines.Left, reference[0] == 'A'), ("right", ReportBorderLines.Right, reference[0] == 'C'),
                ("top", ReportBorderLines.Top, reference[1] == '1'), ("bottom", ReportBorderLines.Bottom, reference[1] == '3') })
            {
                XElement side = border.Element(s + edge.Item1)!;
                if (requested.HasFlag(edge.Item2) && edge.Item3)
                {
                    Assert.Equal("medium", (string?)side.Attribute("style"));
                    Assert.Equal("FFFF0000", (string?)side.Element(s + "color")?.Attribute("rgb"));
                }
                else Assert.Null(side.Attribute("style"));
            }
        }
    }
}
