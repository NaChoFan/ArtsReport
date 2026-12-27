using ArtsReport.Tests.Export.Excel;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Tables;

/// <summary>从真实报表准备到电子表格包，核对内嵌图层不会覆盖原生合并格或生成相交合并区。</summary>
public sealed class TableCellOfficeOutputTests
{
    /// <summary>与父格同起点的复选框和跨越列边界的文字都应保留为独立绘图，内容不作为公式执行。</summary>
    /// <param name="reopen">为真时重新打开内存准备文件，验证浮动层信息能跨会话保留。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XlsxKeepsMergedValueAndPlacesBothDrawingsAboveIt(bool reopen)
    {
        var layout = await PrepareAsync();
        if (reopen)
        {
            using MemoryStream prepared = new();
            await new FpxPreparedLayoutWriter().WriteAsync(prepared, layout, "单元格图层");
            prepared.Position = 0;
            layout = (await new FpxPreparedLayoutReader().ReadAsync(prepared)).Layout;
        }
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Xlsx });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        using ZipArchive zip = new(new MemoryStream(result.Content), ZipArchiveMode.Read);
        var sheet = ReadPart(zip, "xl/worksheets/sheet1.xml");
        XNamespace s = sheet.Root!.Name.Namespace;
        Assert.Equal("A1:E4", (string?)Assert.Single(sheet.Descendants(s + "mergeCell")).Attribute("ref"));
        Assert.Equal("原始值", Assert.Single(sheet.Descendants(s + "t"), node => node.Value.Length > 0).Value);
        Assert.Empty(sheet.Descendants(s + "f"));
        var drawing = ReadPart(zip, "xl/drawings/drawing1.xml");
        XNamespace xdr = drawing.Root!.Name.Namespace;
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        Assert.Equal(new[] { "☐", "=1+1" }, drawing.Descendants(a + "t").Select(node => node.Value));
        Assert.Equal(new[] { ("0", "0"), ("2", "1") }, drawing.Descendants(xdr + "from")
            .Select(node => (node.Element(xdr + "col")!.Value, node.Element(xdr + "row")!.Value)));
        Assert.Equal("90000", (string?)drawing.Descendants(xdr + "ext").First().Attribute("cx"));
        Assert.IsType<CheckBoxLayoutContent>(layout.Pages[0].Bands[0].Components[1].Content);
    }

    /// <summary>ODS 默认严格模式下仍能保留明确的父子叠放关系，绘图使用物理毫米，普通单元格只保留原值。</summary>
    [Fact]
    public async Task OdsKeepsCellValueAndAbsoluteTextFramesWithoutOptIn()
    {
        var result = await new OdsReportExporter().RenderAsync(new() { LayoutDocument = await PrepareAsync(), Format = RenderFormat.Ods });
        using ZipArchive zip = new(new MemoryStream(result.Content), ZipArchiveMode.Read);
        var content = ReadPart(zip, "content.xml");
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
        XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        var cell = Assert.Single(content.Descendants(table + "table-cell"), node => node.Value.Length > 0);
        Assert.Equal("原始值", cell.Value);
        Assert.Equal("5", (string?)cell.Attribute(table + "number-columns-spanned"));
        Assert.Equal(new[] { "☐", "=1+1" }, content.Descendants(draw + "text-box").Select(node => node.Value));
        Assert.Equal(new[] { ("0mm", "0mm"), ("5mm", "1mm") }, content.Descendants(draw + "frame")
            .Select(node => (node.Attribute(svg + "x")!.Value, node.Attribute(svg + "y")!.Value)));
    }

    /// <summary>构造双列合并格，子项包含一个禁止导出的文字，以验证电子表格只绘制已过滤的准备结果。</summary>
    /// <returns>无页边距、固定几何的单页准备文档。</returns>
    private static Task<ReportLayoutDocument> PrepareAsync()
    {
        TableCell cell = new()
        {
            Text = "原始值", ColumnSpan = 2,
            Components =
            [
                new CheckBoxObject { Name = "Check", Width = 2.5, Height = 2.5, Text = "", IsChecked = false },
                new TextObject { Name = "Label", Left = 5, Top = 1, Width = 25, Height = 5, Text = "=1+1", AllowExpressions = false },
                new TextObject { Name = "Omitted", Text = "不导出", Exportable = false },
            ],
        };
        TableObject table = new()
        {
            Width = 40, Height = 12, Columns = [new() { Width = 20 }, new() { Width = 20 }],
            Rows = [new() { Height = 12, Cells = [cell] }],
        };
        ReportPage page = new()
        {
            Settings = new() { LeftMargin = 0, TopMargin = 0 },
            Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 12, Components = [table] }],
        };
        return new ReportLayoutEngine().LayoutAsync(new() { Pages = [page] }, new());
    }

    /// <summary>读取实际工作簿压缩包中的 XML 部件，缺失时直接报告失败。</summary>
    /// <param name="zip">本次导出的工作簿。</param>
    /// <param name="path">相对于压缩包根目录的部件名。</param>
    /// <returns>供结构、位置和层序断言的 XML 文档。</returns>
    private static XDocument ReadPart(ZipArchive zip, string path)
    {
        using var stream = zip.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }
}
