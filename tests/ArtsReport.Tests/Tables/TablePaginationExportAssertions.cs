using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;

namespace ArtsReport.Tests.Tables;

/// <summary>行列分页导出的共享结构门禁；不把文件签名当作多页输出或实际客户端视觉证明。</summary>
internal static class TablePaginationExportAssertions
{
    /// <summary>四页且每页一个表的布局须在六种输出中保留完整页结构。</summary>
    internal static async Task VerifyFourPartsAsync(ReportLayoutDocument layout, string expectedText = "R3")
    {
        Assert.Equal(4, layout.Pages.Count);
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(4, Regex.Matches(Encoding.UTF8.GetString(html.Content), "<table").Count);
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(docx.Content);
        using (ZipArchive zip = new(new MemoryStream(docx.Content)))
        {
            using var part = zip.GetEntry("word/document.xml")!.Open();
            Assert.Equal(4, XDocument.Load(part).Descendants(XName.Get("tbl", "http://schemas.openxmlformats.org/wordprocessingml/2006/main")).Count());
        }
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using (ZipArchive zip = new(new MemoryStream(xlsx.Content)))
            Assert.Equal(4, zip.Entries.Count(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)));
        var pdf = await new PdfReportExporter().RenderAsync(new() { LayoutDocument = layout }); Assert.True(pdf.Content.AsSpan().StartsWith("%PDF"u8));
        Assert.Equal(4, Regex.Matches(Encoding.Latin1.GetString(pdf.Content), @"/Type\s*/Page\b").Count);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var svgXml = XDocument.Parse(Encoding.UTF8.GetString(svg.Content)); Assert.Equal(4, svgXml.Root!.Elements(XName.Get("g", "http://www.w3.org/2000/svg")).Count());
        Assert.Contains(expectedText, Encoding.UTF8.GetString(svg.Content));
        var png = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout });
        using var bitmap = SkiaSharp.SKBitmap.Decode(png.Content);
        Assert.Equal(layout.Pages.Sum(page => (int)Math.Ceiling(LayoutUnitConverter.MillimetersToPixels(page.Height)) + 12), bitmap.Height);
    }
}
