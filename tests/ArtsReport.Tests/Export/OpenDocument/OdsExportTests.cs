using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>从正式默认渲染服务和Report文件/流出口验证原生ODF包，不接受XLSX改名或CSV代替。</summary>
public sealed class OdsExportTests
{
    private const RenderFormat Ods = (RenderFormat)7;
    private const string MediaType = "application/vnd.oasis.opendocument.spreadsheet";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

    /// <summary>新增ODS枚举值只能追加，已编译调用方依赖的七种旧整数值保持不变。</summary>
    [Fact]
    public void OdsIsAdditiveAndOldFormatNumbersRemainStable()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }, new[] { (int)RenderFormat.Html, (int)RenderFormat.Pdf, (int)RenderFormat.Xlsx,
            (int)RenderFormat.Docx, (int)RenderFormat.Csv, (int)RenderFormat.Svg, (int)RenderFormat.Png });
        Assert.Equal("Ods", Enum.GetName(typeof(RenderFormat), Ods));
    }

    /// <summary>实际ZIP首项必须是不压缩且无extra field的mimetype；manifest与所有XML部件一致。</summary>
    [Fact]
    public async Task NativePackageHasCorrectFirstStoredMimetypeAndManifest()
    {
        var result = await ExportAsync(new());
        Assert.Equal(Ods, result.Format); Assert.Equal(MediaType, result.ContentType);
        Assert.Equal((ushort)0, BitConverter.ToUInt16(result.Content, 8)); // 首项压缩方法必须为STORED。
        Assert.Equal((ushort)0, BitConverter.ToUInt16(result.Content, 28));
        using ZipArchive zip = Open(result.Content);
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        using var reader = new StreamReader(zip.Entries[0].Open(), Encoding.UTF8); Assert.Equal(MediaType, await reader.ReadToEndAsync());
        Assert.Null(zip.GetEntry("xl/workbook.xml"));
        XDocument manifest = Xml(zip, "META-INF/manifest.xml");
        var entries = manifest.Descendants(Manifest + "file-entry").ToDictionary(e => e.Attribute(Manifest + "full-path")!.Value);
        Assert.Equal(MediaType, entries["/"].Attribute(Manifest + "media-type")?.Value);
        foreach (string part in new[] { "content.xml", "styles.xml", "meta.xml" })
        {
            Assert.NotNull(zip.GetEntry(part)); Assert.Equal("text/xml", entries[part].Attribute(Manifest + "media-type")?.Value);
            Assert.Equal("1.3", Xml(zip, part).Root!.Attribute(Office + "version")?.Value);
        }
    }

    /// <summary>原始类型单独写入ODF值属性，保留前导零与公式原文，禁止由显示文字猜数。</summary>
    [Fact]
    public async Task TypedValuesAreSeparateFromDisplayTextAndFormulaLikeStrings()
    {
        var values = new TextLayoutContent[]
        {
            new() { Text = "37.50元", NumericValue = 37.5 },
            new() { Text = "日期", DateTimeValue = new DateTime(2026, 11, 28, 13, 14, 15) },
            new() { Text = "49:02:03", TimeSpanValue = new TimeSpan(2, 1, 2, 3) },
            new() { Text = "0012", NumericValue = 12, PreserveText = true },
            new() { Text = "=HYPERLINK(\"https://example.invalid\",\"保留\")" },
            new() { Text = "1234" }
        };
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 80, Height = 100, Bands = [new()
        { Components = values.Select((value, i) => new LayoutComponent { Bounds = new(0, i * 8, 40, 8), Content = value }).ToList() }] }] };
        var result = await ExportAsync(layout, new XlsxExportOptions { AllowFormulas = true });
        using ZipArchive zip = Open(result.Content);
        var cells = Xml(zip, "content.xml").Descendants(Table + "table-cell").Where(c => c.Attribute(Office + "value-type") is not null).ToArray();
        Assert.Equal(6, cells.Length);
        Assert.Equal("float", cells[0].Attribute(Office + "value-type")?.Value); Assert.Equal("37.5", cells[0].Attribute(Office + "value")?.Value);
        Assert.Equal("date", cells[1].Attribute(Office + "value-type")?.Value); Assert.StartsWith("2026-11-28T13:14:15", cells[1].Attribute(Office + "date-value")!.Value);
        Assert.Equal("time", cells[2].Attribute(Office + "value-type")?.Value); Assert.Equal("P2DT1H2M3S", cells[2].Attribute(Office + "time-value")?.Value);
        Assert.Equal("string", cells[3].Attribute(Office + "value-type")?.Value); Assert.Equal("0012", cells[3].Element(Text + "p")?.Value);
        Assert.Equal("string", cells[4].Attribute(Office + "value-type")?.Value); Assert.Empty(cells[4].Attributes(Table + "formula"));
        Assert.Equal("string", cells[5].Attribute(Office + "value-type")?.Value);
    }

    /// <summary>保留原生纵向合并、覆盖格、毫米列宽与行高，并输出显式边线、字体、底色和对齐。</summary>
    [Fact]
    public async Task MergedNativeCellsKeepGeometryAndResolvedStyles()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 80, Height = 100, Bands = [new() { Components = [new()
        { Bounds = new(5, 6, 40, 20), FontFamily = "Arial", FontSize = 11, Bold = true, Background = "#FFFFCC",
            BorderColor = "#123456", BorderWidth = 2, Content = new TableLayoutContent { ColumnWidths = [10, 30], Rows = [
            new() { Height = 10, Cells = [new() { Text = "合并", RowSpan = 2, BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom },
                new() { Text = "37.50", NumericValue = 37.5, FormatString = "0.00", Bold = false, HorizontalAlignment = TextHorizontalAlignment.Right,
                    Padding = new() { Left = 1, Right = 2, Top = 3, Bottom = 4 } }] },
            new() { Height = 10, Cells = [new() { Text = "下一行" }] } ] } } ] }] }] };
        var result = await ExportAsync(layout); using ZipArchive zip = Open(result.Content); XDocument content = Xml(zip, "content.xml");
        XElement merged = content.Descendants(Table + "table-cell").Single(c => c.Element(Text + "p")?.Value == "合并");
        Assert.Equal("2", merged.Attribute(Table + "number-rows-spanned")?.Value);
        Assert.Single(content.Descendants(Table + "covered-table-cell"));
        var styles = content.Descendants(Style + "style").ToDictionary(s => s.Attribute(Style + "name")!.Value);
        XElement border = styles[merged.Attribute(Table + "style-name")!.Value].Element(Style + "table-cell-properties")!;
        Assert.Contains("#123456", border.Attribute(Fo + "border-left")!.Value); Assert.Equal("none", border.Attribute(Fo + "border-top")?.Value);
        Assert.Equal("#FFFFCC", border.Attribute(Fo + "background-color")?.Value);
        XElement amount = content.Descendants(Table + "table-cell").Single(c => c.Attribute(Office + "value")?.Value == "37.5");
        XElement amountStyle = styles[amount.Attribute(Table + "style-name")!.Value];
        Assert.Equal("normal", amountStyle.Element(Style + "text-properties")?.Attribute(Fo + "font-weight")?.Value);
        Assert.Equal("1mm", amountStyle.Element(Style + "table-cell-properties")?.Attribute(Fo + "padding-left")?.Value);
        Assert.Equal("right", amountStyle.Element(Style + "paragraph-properties")?.Attribute(Fo + "text-align")?.Value);
        Assert.Contains(content.Descendants(Style + "table-column-properties"), p => p.Attribute(Style + "column-width")?.Value == "30mm");
        Assert.Contains(content.Descendants(Style + "table-row-properties"), p => p.Attribute(Style + "row-height")?.Value == "10mm");
    }

    /// <summary>空文档生成一张空表，多页保持各自工作表，Unicode、空白、制表与换行不被XML折叠。</summary>
    [Fact]
    public async Task EmptyPagesAndExactWhitespaceArePreserved()
    {
        var empty = await ExportAsync(new()); using (ZipArchive zip = Open(empty.Content))
            Assert.Single(Xml(zip, "content.xml").Descendants(Table + "table"));
        var result = await ExportAsync(new() { Pages = [new() { Width = 50, Height = 50, Bands = [new() { Components = [new()
        { Bounds = new(0, 0, 30, 20), Content = new TextLayoutContent { Text = "汉  字\t😀\n<&>" } }] }] }, new()] });
        using ZipArchive archive = Open(result.Content); XDocument content = Xml(archive, "content.xml");
        Assert.Equal(new[] { "Page1", "Page2" }, content.Descendants(Table + "table").Select(t => t.Attribute(Table + "name")!.Value));
        XElement text = content.Descendants(Text + "p").Single();
        Assert.Contains(text.Descendants(Text + "s"), s => s.Attribute(Text + "c")?.Value == "2");
        Assert.Single(text.Descendants(Text + "tab")); Assert.Single(text.Descendants(Text + "line-break")); Assert.Contains("😀", text.Value); Assert.Contains("<&>", text.Value);
    }

    /// <summary>容器后代沿用绝对坐标，隐藏组件不输出，元数据只来自渲染上下文。</summary>
    [Fact]
    public async Task ContainerVisibilityAndMetadataReachNativeParts()
    {
        var context = new RenderContext { Format = Ods, Title = "合成标题", Author = "测试作者", Subject = "说明",
            LayoutDocument = new() { Pages = [new() { Width = 80, Height = 100, Bands = [new() { Components = [
            new() { Bounds = new(5, 5, 40, 30), Content = new ContainerLayoutContent { Components = [new()
            { Bounds = new(2, 3, 20, 8), Content = new TextLayoutContent { Text = "子项" } }] } },
            new() { IsVisible = false, Bounds = new(0, 0, 20, 8), Content = new TextLayoutContent { Text = "隐藏" } } ] }] }] } };
        var result = await ReportRenderServiceFactory.CreateDefault().RenderAsync(context); using ZipArchive zip = Open(result.Content);
        string content = Xml(zip, "content.xml").ToString(); Assert.Contains("子项", content); Assert.DoesNotContain("隐藏", content);
        XNamespace dc = "http://purl.org/dc/elements/1.1/"; XDocument meta = Xml(zip, "meta.xml");
        Assert.Equal("合成标题", meta.Descendants(dc + "title").Single().Value); Assert.Equal("测试作者", meta.Descendants(dc + "creator").Single().Value);
        Assert.Contains(Xml(zip, "content.xml").Descendants(Style + "table-column-properties"), p => p.Attribute(Style + "column-width")?.Value == "7mm");
    }

    /// <summary>正式Report出口能写真实ODS并保持快照；预取消不写流或覆盖原文件。</summary>
    [Fact]
    public async Task FormalReportExportsNativeFileAndPreservesCancellationTargets()
    {
        using Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><TextObject Text='正式出口'/></DataBand></ReportPage></pages></preparedreport>"));
        await report.LoadPreparedAsync(input); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(Ods, output);
        using (ZipArchive zip = Open(output.ToArray())) Assert.Contains("正式出口", Xml(zip, "content.xml").ToString());
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old"); using CancellationTokenSource canceled = new(); canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.ExportAsync(Ods, path, canceled.Token));
            Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
            await report.ExportAsync(Ods, path); using ZipArchive zip = Open(await File.ReadAllBytesAsync(path));
            Assert.NotNull(zip.GetEntry("META-INF/manifest.xml")); Assert.Same(snapshot, report.PreparedPages);
        }
        finally { File.Delete(path); }
    }

    /// <summary>测试原生ODS格式的正式默认入口；7在实现前是未注册格式，构成缺失能力的实际红例。</summary>
    /// <param name="layout">合成布局。</param>
    /// <param name="options">其他格式选项应被安全忽略。</param>
    /// <returns>真实渲染结果。</returns>
    private static Task<RenderResult> ExportAsync(ReportLayoutDocument layout, object? options = null) =>
        ReportRenderServiceFactory.CreateDefault().RenderAsync(new() { LayoutDocument = layout, Format = Ods, FormatOptions = options });

    /// <summary>只读打开实际ZIP，关闭ZIP时同时关闭其自有内存流。</summary>
    /// <param name="bytes">完整产物。</param>
    /// <returns>调用方负责释放的归档。</returns>
    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes), ZipArchiveMode.Read);

    /// <summary>从指定包部件读取XML。</summary>
    /// <param name="archive">实际归档。</param>
    /// <param name="name">部件路径。</param>
    /// <returns>解析的XML。</returns>
    private static XDocument Xml(ZipArchive archive, string name)
    {
        using Stream stream = archive.GetEntry(name)!.Open(); return XDocument.Load(stream);
    }
}
