using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Rendering;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Export.Pdf;
using SkiaSharp;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Tables;

/// <summary>单格换行三模板、统一绘制样式、Office实际包与设计器副本边界。</summary>
public sealed class TableWordWrapTests
{
    /// <summary>原生WordWrap往返后到达布局及输出：关闭仅保留显式换行，XLSX/DOCX保存相同策略。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json, true)] [InlineData(TemplateFormat.Xml, true)] [InlineData(TemplateFormat.Frx, true)]
    [InlineData(TemplateFormat.Json, false)] [InlineData(TemplateFormat.Xml, false)] [InlineData(TemplateFormat.Frx, false)]
    public async Task CellWrapSurvivesTemplatesAndActualExports(TemplateFormat format, bool wrap)
    {
        string source = $"<Report><ReportPage><ReportTitleBand Height='151.2'><TableObject Width='37.8' Height='151.2'><TableRow Height='151.2'><TableCell Text='alpha beta gamma&#10;second line' WordWrap='{wrap}'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var model = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]); Assert.Equal(wrap, model.Rows[0].Cells[0].WordWrap);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var component = Assert.Single(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        var cell = Assert.Single(Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Cells);
        Assert.Equal(wrap, cell.WordWrap); Assert.Equal(wrap, Assert.IsType<TextLayoutContent>(TableCellStyleResolver.Resolve(component, cell).Content).WordWrap);
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Contains(wrap ? "white-space:pre-wrap;" : "white-space:pre;overflow-wrap:normal;", html);
        var svg = await new SvgReportExporter().RenderAsync(new() { LayoutDocument = layout });
        var svgXml = XDocument.Parse(Encoding.UTF8.GetString(svg.Content)); XNamespace s = "http://www.w3.org/2000/svg";
        int lines = svgXml.Descendants(s + "tspan").Count(); if (wrap) Assert.True(lines > 2); else Assert.Equal(2, lines);
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using ZipArchive excel = new(new MemoryStream(xlsx.Content)); XNamespace x = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var sheetStream = excel.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var sheet = XDocument.Load(sheetStream);
        var textCell = Assert.Single(sheet.Descendants(x + "c").Where(item => item.Descendants(x + "t").Any(text => text.Value.Contains("alpha", StringComparison.Ordinal))));
        using var stylesStream = excel.GetEntry("xl/styles.xml")!.Open(); var styles = XDocument.Load(stylesStream);
        int index = int.Parse(textCell.Attribute("s")?.Value ?? "0"); var alignment = styles.Root!.Element(x + "cellXfs")!.Elements(x + "xf").ElementAt(index).Element(x + "alignment");
        Assert.Equal(wrap, (string?)alignment?.Attribute("wrapText") == "1");
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(docx.Content);
        using ZipArchive word = new(new MemoryStream(docx.Content)); using var docStream = word.GetEntry("word/document.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Assert.Equal(wrap ? 0 : 1, XDocument.Load(docStream).Descendants(w + "noWrap").Count());
    }

    /// <summary>样式/矩形粘贴共用副本必须保留换行和禁止表达式，仍不能覆盖目标跨度。</summary>
    [Fact]
    public void CellCopyKeepsWrapAndLiteralFlagsWithoutChangingSpans()
    {
        TableCell source = new() { Text = "[Rows.Name]", AllowExpressions = false, WordWrap = false, ColumnSpan = 2, Padding = new() { Left = 1 } };
        TableCell target = new() { ColumnSpan = 3, RowSpan = 4 };
        var copy = typeof(DesignerState).GetMethod("CopyTableCellContentAndStyle", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(copy); copy.Invoke(null, [source, target]);
        Assert.False(target.WordWrap); Assert.False(target.AllowExpressions); Assert.Equal(3, target.ColumnSpan); Assert.Equal(4, target.RowSpan);
        Assert.NotSame(source.Padding, target.Padding); source.Padding.Left = 9; Assert.Equal(1, target.Padding!.Left);
        Assert.Contains("white-space:pre;", DesignerComponentVisualBuilder.BuildTableCellStyle(target));
    }

    /// <summary>通过PDF实际绘制入口检查墨迹：关闭换行时首行以下为空，开启时产生后续行，不仅检查样式属性。</summary>
    [Fact]
    public void PdfTableCellWrapChangesActualRasterRows()
    {
        Assert.Equal(0, Ink(false)); Assert.True(Ink(true) > 0);
        static int Ink(bool wrap)
        {
            using SKBitmap bitmap = new(220, 160); using SKCanvas canvas = new(bitmap); canvas.Clear(SKColors.White);
            LayoutComponent component = new() { Bounds = new(3, 3, 20, 35), FontFamily = "Arial", FontSize = 20,
                Foreground = "#000000", BorderLines = ReportBorderLines.None,
                Content = new TableLayoutContent { ColumnWidths = [20], Rows = [new() { Height = 35,
                    Cells = [new() { Text = "MMMMMMMMMMMM", WordWrap = wrap, ColumnSpan = 1, RowSpan = 1, BorderLines = ReportBorderLines.None }] }] } };
            SkiaPdfWriter.DrawComponent(canvas, component, SKPoint.Empty); canvas.Flush(); int count = 0;
            for (int y = 50; y < 95; y++) for (int x = 12; x < 60; x++)
                if (bitmap.GetPixel(x, y).Red < 128) count++;
            return count;
        }
    }
}
