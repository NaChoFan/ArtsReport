using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Export.Excel;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>验证实际XLSX页签颜色、逐表覆盖、默认结构和正式出口失败保旧。</summary>
public sealed class XlsxTabColorTests
{
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>RGB/ARGB按现有颜色转换输出，页签属性位于sheetPr首部且不改变冻结与打印配置。</summary>
    /// <param name="color">调用方颜色。</param>
    /// <param name="expected">原生ARGB颜色。</param>
    [Theory]
    [InlineData("#12abEf", "FF12ABEF")]
    [InlineData("112233", "FF112233")]
    [InlineData("#8012abef", "8012ABEF")]
    [InlineData(" AAbbCC ", "FFAABBCC")]
    public async Task TabColorUsesNativeArgbWithoutChangingOtherOptions(string color, string expected)
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new(),
            FormatOptions = new XlsxExportOptions { TabColor = color, FrozenRowCount = 1, FrozenColumnCount = 2, FitToPage = true } });
        XlsxSchemaValidationTests.AssertValid(result.Content); XDocument sheet = ReadSheet(result.Content, 1);
        XElement properties = sheet.Root!.Element(Spreadsheet + "sheetPr")!;
        Assert.Equal(Spreadsheet + "tabColor", properties.Elements().First().Name);
        Assert.Equal(expected, properties.Element(Spreadsheet + "tabColor")?.Attribute("rgb")?.Value);
        Assert.Equal("1", properties.Element(Spreadsheet + "pageSetUpPr")?.Attribute("fitToPage")?.Value);
        Assert.Equal("C2", sheet.Descendants(Spreadsheet + "pane").Single().Attribute("topLeftCell")?.Value);
    }

    /// <summary>逐表颜色可清除统一颜色，缺省表沿用统一值；空页同样可配置。</summary>
    [Fact]
    public async Task WorksheetColorsOverrideAndClearGlobalColor()
    {
        ReportLayoutDocument layout = new() { Pages = [new(), new(), new()] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout,
            FormatOptions = new XlsxExportOptions { TabColor = "#AA1122",
                WorksheetTabColors = new Dictionary<int, string?> { [1] = null, [2] = "#336699" } } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        Assert.Null(ReadSheet(result.Content, 1).Descendants(Spreadsheet + "tabColor").SingleOrDefault());
        Assert.Equal("FF336699", ReadSheet(result.Content, 2).Descendants(Spreadsheet + "tabColor").SingleOrDefault()?.Attribute("rgb")?.Value);
        Assert.Equal("FFAA1122", ReadSheet(result.Content, 3).Descendants(Spreadsheet + "tabColor").SingleOrDefault()?.Attribute("rgb")?.Value);
    }

    /// <summary>全默认与空覆盖集合不制造页签颜色元素，保持旧工作簿默认视图。</summary>
    [Fact]
    public async Task DefaultAndEmptyMapHaveNoTabColor()
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new(),
            FormatOptions = new XlsxExportOptions { WorksheetTabColors = new Dictionary<int, string?>() } });
        XlsxSchemaValidationTests.AssertValid(result.Content);
        Assert.Empty(ReadSheet(result.Content, 1).Descendants(Spreadsheet + "tabColor"));
    }

    /// <summary>非法颜色不能经原有宽松颜色转换静默回退为黑色；正式流出口保持原字节。</summary>
    /// <param name="color">格式或内容不合法的颜色。</param>
    [Theory]
    [InlineData("")] [InlineData(" ")] [InlineData("#abc")] [InlineData("#1234567")]
    [InlineData("#12gg34")] [InlineData("red")] [InlineData("##123456")] [InlineData("<color/>")]
    public async Task InvalidColorsPreserveOutput(string color)
    {
        using Report report = await PreparedReportAsync(); using MemoryStream output = new(); output.WriteByte(42);
        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => report.ExportAsync(RenderFormat.Xlsx, output,
            new XlsxExportOptions { TabColor = color }, default));
        Assert.Equal("TabColor", error.ParamName); Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>逐表颜色沿用冻结配置的一基输出序号边界，无效键不得静默忽略。</summary>
    /// <param name="number">无效工作表序号。</param>
    [Theory]
    [InlineData(0)] [InlineData(2)]
    public async Task InvalidWorksheetNumbersAreRejected(int number)
    {
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new XlsxReportExporter().RenderAsync(new()
        { LayoutDocument = new(), FormatOptions = new XlsxExportOptions { WorksheetTabColors = new Dictionary<int, string?> { [number] = "#123456" } } }));
        Assert.Equal("WorksheetTabColors", error.ParamName);
    }

    /// <summary>逐表非法颜色提供准确参数路径，防止合法统一值遮蔽坏覆盖条目。</summary>
    [Fact]
    public async Task InvalidWorksheetColorReportsItsLocation()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => new XlsxReportExporter().RenderAsync(new()
        { LayoutDocument = new(), FormatOptions = new XlsxExportOptions { TabColor = "#123456",
            WorksheetTabColors = new Dictionary<int, string?> { [1] = "#GGHHII" } } }));
        Assert.Equal("WorksheetTabColors[1]", error.ParamName);
    }

    /// <summary>正式Report出口逐次传递颜色；后续旧入口不泄漏配置，文件失败保留原内容。</summary>
    [Fact]
    public async Task FormalReportEntriesKeepColorsPerCallAndPreserveFile()
    {
        using Report report = await PreparedReportAsync(); var snapshot = report.PreparedPages;
        XlsxExportOptions options = new() { TabColor = "#124578" };
        var configured = await report.RenderPreparedAsync(RenderFormat.Xlsx, options, default);
        Assert.Equal("FF124578", ReadSheet(configured.Content, 1).Descendants(Spreadsheet + "tabColor").SingleOrDefault()?.Attribute("rgb")?.Value);
        Assert.Empty(ReadSheet((await report.RenderPreparedAsync(RenderFormat.Xlsx, default)).Content, 1).Descendants(Spreadsheet + "tabColor"));
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-tabcolor-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old");
            await Assert.ThrowsAsync<ArgumentException>(() => report.ExportAsync(RenderFormat.Xlsx, path, new XlsxExportOptions { TabColor = "bad" }, default));
            Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
            await report.ExportAsync(RenderFormat.Xlsx, path, options, default);
            byte[] file = await File.ReadAllBytesAsync(path); XlsxSchemaValidationTests.AssertValid(file);
            Assert.Equal("FF124578", ReadSheet(file, 1).Descendants(Spreadsheet + "tabColor").SingleOrDefault()?.Attribute("rgb")?.Value);
            Assert.Same(snapshot, report.PreparedPages);
        }
        finally { File.Delete(path); }
    }

    /// <summary>读取真实ZIP工作表，不以选项对象本身作为颜色通过证据。</summary>
    /// <param name="content">完整工作簿。</param>
    /// <param name="number">一基输出序号。</param>
    /// <returns>工作表XML。</returns>
    private static XDocument ReadSheet(byte[] content, int number)
    {
        using MemoryStream input = new(content); using ZipArchive zip = new(input, ZipArchiveMode.Read);
        using Stream xml = zip.GetEntry($"xl/worksheets/sheet{number}.xml")!.Open(); return XDocument.Load(xml);
    }

    /// <summary>经真实准备文件入口创建无外部依赖的合成报表。</summary>
    /// <returns>调用方负责释放的报表。</returns>
    private static async Task<Report> PreparedReportAsync()
    {
        Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><TextObject Text='颜色'/></DataBand></ReportPage></pages></preparedreport>"));
        await report.LoadPreparedAsync(input); return report;
    }
}
