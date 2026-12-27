using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Tables;

/// <summary>
/// 验证 FastReport 不等宽表格列在常用结构化和矢量导出中的宽度保真。
/// </summary>
public sealed class TableColumnWidthExportTests
{
    /// <summary>验证 SVG 表格按 20/45/35 的真实比例绘制三列。</summary>
    [Fact]
    public async Task SvgExporterUsesDeclaredTableColumnWidths()
    {
        RenderResult result = await new SvgReportExporter().RenderAsync(new RenderContext { LayoutDocument = CreateLayout(), Format = RenderFormat.Svg });
        XDocument svg = XDocument.Parse(Encoding.UTF8.GetString(result.Content));
        // 选择性格框改为四条独立线，不再依赖固定灰色闭合rect；首行上边长度即实际列宽。
        XElement[] edges = svg.Descendants().Where(element => (string?)element.Attribute("class") == "table-cell-border").ToArray();
        Assert.Equal(24, edges.Length);
        double[] widths = edges.Where(element => (string?)element.Attribute("y1") == "0" && (string?)element.Attribute("y2") == "0")
            .Select(element => double.Parse((string)element.Attribute("x2")!, CultureInfo.InvariantCulture)
                - double.Parse((string)element.Attribute("x1")!, CultureInfo.InvariantCulture)).ToArray();

        Assert.Equal(3, widths.Length);
        Assert.InRange(widths[0] / widths.Sum(), 0.199, 0.201);
        Assert.InRange(widths[1] / widths.Sum(), 0.449, 0.451);
        Assert.InRange(widths[2] / widths.Sum(), 0.349, 0.351);
    }

    /// <summary>验证 DOCX 使用 tblGrid 和 tcW 保存三列的相对宽度。</summary>
    [Fact]
    public async Task DocxExporterWritesUnevenTableGridWidths()
    {
        RenderResult result = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = CreateLayout(), Format = RenderFormat.Docx });
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument document = LoadXml(archive, "word/document.xml");
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        double[] widths = document.Descendants(word + "tblGrid").Single().Elements(word + "gridCol")
            .Select(element => double.Parse((string)element.Attribute(word + "w")!, CultureInfo.InvariantCulture)).ToArray();

        Assert.Equal(3, widths.Length);
        Assert.InRange(widths[0] / widths.Sum(), 0.199, 0.201);
        Assert.InRange(widths[1] / widths.Sum(), 0.449, 0.451);
        Assert.InRange(widths[2] / widths.Sum(), 0.349, 0.351);
    }

    /// <summary>验证 XLSX 工作表列宽保留不等宽表格的相对比例。</summary>
    [Fact]
    public async Task XlsxExporterWritesUnevenWorksheetColumnWidths()
    {
        RenderResult result = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = CreateLayout(), Format = RenderFormat.Xlsx });
        using MemoryStream stream = new(result.Content);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        XDocument sheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        double[] widths = sheet.Descendants(spreadsheet + "col").Take(3)
            .Select(element => double.Parse((string)element.Attribute("width")!, CultureInfo.InvariantCulture)).ToArray();

        // 校验实际像素宽度，而非已经淘汰的 0.5字符/mm 实现细节；累计边界为 0/76/246/378px。
        double[] pixels = widths.Select(width => Math.Truncate((256 * width + Math.Truncate(128d / 7)) / 256 * 7)).ToArray();
        Assert.Equal([76d, 170d, 132d], pixels);
        Assert.Equal(378, pixels.Sum());
    }

    /// <summary>验证 XLSX 与 DOCX 都保存复杂表头的横向、纵向合并区域。</summary>
    [Fact]
    public async Task StructuredExportersPreserveMergedTableHeader()
    {
        ReportLayoutDocument layout = CreateMergedHeaderLayout();
        RenderResult xlsxResult = await new XlsxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Xlsx });
        using MemoryStream xlsxStream = new(xlsxResult.Content);
        using ZipArchive xlsxArchive = new(xlsxStream, ZipArchiveMode.Read);
        XDocument sheet = LoadXml(xlsxArchive, "xl/worksheets/sheet1.xml");
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        string[] mergedRanges = sheet.Descendants(spreadsheet + "mergeCell").Select(element => (string)element.Attribute("ref")!).ToArray();
        Assert.Contains("A1:C1", mergedRanges);
        Assert.Contains("A2:A3", mergedRanges);

        RenderResult docxResult = await new DocxReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Docx });
        using MemoryStream docxStream = new(docxResult.Content);
        using ZipArchive docxArchive = new(docxStream, ZipArchiveMode.Read);
        XDocument document = LoadXml(docxArchive, "word/document.xml");
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Assert.Contains(document.Descendants(word + "gridSpan"), element => (string?)element.Attribute(word + "val") == "3");
        Assert.Contains(document.Descendants(word + "vMerge"), element => (string?)element.Attribute(word + "val") == "restart");
        Assert.Contains(document.Descendants(word + "vMerge"), element => (string?)element.Attribute(word + "val") == "continue");
    }

    /// <summary>创建三列宽度分别为 20、45、35 毫米的统一布局样本。</summary>
    private static ReportLayoutDocument CreateLayout() => new()
    {
        Pages = [new ReportLayoutPage
        {
            Width = 120,
            Height = 80,
            Bands = [new LayoutBand
            {
                Bounds = new LayoutRectangle(0, 0, 100, 20),
                Components = [new LayoutComponent
                {
                    SourceName = "UnevenTable",
                    ComponentKind = "TableObject",
                    Bounds = new LayoutRectangle(0, 0, 100, 16),
                    Content = new TableLayoutContent
                    {
                        ColumnWidths = [20, 45, 35],
                        Rows =
                        [
                            new TableLayoutRow { Height = 8, Cells = [new TableLayoutCell { Text = "A" }, new TableLayoutCell { Text = "B" }, new TableLayoutCell { Text = "C" }] },
                            new TableLayoutRow { Height = 8, Cells = [new TableLayoutCell { Text = "1" }, new TableLayoutCell { Text = "2" }, new TableLayoutCell { Text = "3" }] },
                        ],
                    },
                }],
            }],
        }],
    };

    /// <summary>创建包含三列总标题和两行地区标题的复杂表头布局。</summary>
    private static ReportLayoutDocument CreateMergedHeaderLayout() => new()
    {
        Pages = [new ReportLayoutPage
        {
            Width = 120,
            Height = 80,
            Bands = [new LayoutBand
            {
                Bounds = new LayoutRectangle(0, 0, 90, 30),
                Components = [new LayoutComponent
                {
                    SourceName = "MergedHeaderTable",
                    ComponentKind = "TableObject",
                    Bounds = new LayoutRectangle(0, 0, 90, 30),
                    Content = new TableLayoutContent
                    {
                        ColumnWidths = [30, 30, 30],
                        Rows =
                        [
                            new TableLayoutRow { Height = 10, Cells = [new TableLayoutCell { Text = "销售汇总", ColumnSpan = 3 }] },
                            new TableLayoutRow { Height = 10, Cells = [new TableLayoutCell { Text = "地区", RowSpan = 2 }, new TableLayoutCell { Text = "收入" }, new TableLayoutCell { Text = "成本" }] },
                            new TableLayoutRow { Height = 10, Cells = [new TableLayoutCell { Text = "100" }, new TableLayoutCell { Text = "80" }] },
                        ],
                    },
                }],
            }],
        }],
    };

    /// <summary>从 Open XML 包中读取指定 XML 部件。</summary>
    private static XDocument LoadXml(ZipArchive archive, string path)
    {
        using Stream stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }
}
