using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>从正式出口检查ODS原生视图部件，覆盖单/双轴、逐表替换、默认保留和失败时目标保旧。</summary>
public sealed class OdsFreezePaneTests
{
    private static readonly XNamespace Config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

    /// <summary>冻结数量独立于已使用单元格，Calc固定模式2与活动区域2/3必须和滚动起点一致。</summary>
    /// <param name="rows">顶部行数。</param>
    /// <param name="columns">左侧列数。</param>
    /// <param name="active">Calc的下左或下右活动区域。</param>
    [Theory]
    [InlineData(2, 3, 3)] [InlineData(2, 0, 2)] [InlineData(0, 3, 3)]
    [InlineData(1048575, 16383, 3)] [InlineData(50, 26, 3)]
    public async Task NativeSettingsKeepAxesCountsAndScrollingOrigin(int rows, int columns, int active)
    {
        byte[] bytes = await ExportAsync(new OdsExportOptions { FrozenRowCount = rows, FrozenColumnCount = columns });
        using ZipArchive zip = Open(bytes); XElement entry = Sheet(zip, "Page1");
        AssertSetting(entry, "HorizontalSplitMode", "short", columns == 0 ? 0 : 2);
        AssertSetting(entry, "VerticalSplitMode", "short", rows == 0 ? 0 : 2);
        AssertSetting(entry, "HorizontalSplitPosition", "int", columns); AssertSetting(entry, "VerticalSplitPosition", "int", rows);
        AssertSetting(entry, "ActiveSplitRange", "short", active);
        AssertSetting(entry, "CursorPositionX", "int", columns); AssertSetting(entry, "CursorPositionY", "int", rows);
        AssertSetting(entry, "PositionLeft", "int", 0); AssertSetting(entry, "PositionRight", "int", columns);
        AssertSetting(entry, "PositionTop", "int", 0); AssertSetting(entry, "PositionBottom", "int", rows);
        XDocument settings = Xml(zip, "settings.xml");
        Assert.Equal(Office + "document-settings", settings.Root!.Name);
        Assert.Equal("ooo:view-settings", settings.Descendants(Config + "config-item-set").Single().Attribute(Config + "name")?.Value);
        Assert.Equal("Views", settings.Descendants(Config + "config-item-map-indexed").Single().Attribute(Config + "name")?.Value);
        Assert.Contains(settings.Descendants(Config + "config-item"), e => e.Attribute(Config + "name")?.Value == "ActiveTable" && e.Value == "Page1");
        Assert.Contains(Xml(zip, "META-INF/manifest.xml").Descendants(Manifest + "file-entry"),
            e => e.Attribute(Manifest + "full-path")?.Value == "settings.xml" && e.Attribute(Manifest + "media-type")?.Value == "text/xml");
    }

    /// <summary>旧默认、显式零及其他格式选项都不创建冻结视图；仅配置视图不更改单元格、样式或元数据。</summary>
    [Fact]
    public async Task DefaultIsUnfrozenAndFrozenViewsDoNotAlterContentParts()
    {
        byte[] original = await ExportAsync(null);
        foreach (object? options in new object?[] { new OdsExportOptions(), new OdsExportOptions { WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions> { [1] = new() } },
            new XlsxExportOptions { FrozenRowCount = 2, FrozenColumnCount = 3 } })
        {
            using ZipArchive zip = Open(await ExportAsync(options)); Assert.Null(zip.GetEntry("settings.xml"));
        }
        using ZipArchive baseline = Open(original), frozen = Open(await ExportAsync(new OdsExportOptions { FrozenRowCount = 2 }));
        foreach (string name in new[] { "content.xml", "styles.xml", "meta.xml" })
            Assert.Equal(Xml(baseline, name).ToString(), Xml(frozen, name).ToString());
    }

    /// <summary>逐表配置完整替换两轴、允许取消、未命中回退；输出序号不由重置后的逻辑页码决定。</summary>
    [Fact]
    public async Task WorksheetOverridesReplaceBothAxesByActualOutputOrder()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { PageNumber = 4, LogicalPageNumber = 1 }, new() { PageNumber = 8, LogicalPageNumber = 1 }, new()] };
        using ZipArchive zip = Open(await ExportAsync(new OdsExportOptions { FrozenRowCount = 2, FrozenColumnCount = 3,
            WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions> { [1] = new() { FrozenColumnCount = 1 }, [2] = new() } }, layout));
        AssertSetting(Sheet(zip, "Page1"), "VerticalSplitMode", "short", 0);
        AssertSetting(Sheet(zip, "Page1"), "HorizontalSplitPosition", "int", 1);
        AssertSetting(Sheet(zip, "Page2"), "HorizontalSplitMode", "short", 0);
        AssertSetting(Sheet(zip, "Page2"), "VerticalSplitMode", "short", 0);
        AssertSetting(Sheet(zip, "Page3"), "HorizontalSplitPosition", "int", 3);
        AssertSetting(Sheet(zip, "Page3"), "VerticalSplitPosition", "int", 2);
    }

    /// <summary>空文档的兜底表仍是一号表，空映射和未指定映射保持相同统一策略。</summary>
    [Fact]
    public async Task EmptyDocumentAndEmptyMapUseTheSameSheetContract()
    {
        using ZipArchive empty = Open(await ExportAsync(new OdsExportOptions { WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions> { [1] = new() { FrozenColumnCount = 26 } } }, new()));
        AssertSetting(Sheet(empty, "Page1"), "HorizontalSplitPosition", "int", 26);
        using ZipArchive global = Open(await ExportAsync(new OdsExportOptions { FrozenRowCount = 3 }));
        using ZipArchive map = Open(await ExportAsync(new OdsExportOptions { FrozenRowCount = 3, WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions>() }));
        Assert.Equal(Xml(global, "settings.xml").ToString(), Xml(map, "settings.xml").ToString());
    }

    /// <summary>顶部重复打印表头与屏幕冻结是不同策略，旧ODS表头不会隐式变成冻结行。</summary>
    [Fact]
    public async Task RepeatHeaderDoesNotImplicitlyFreezeOds()
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [new()
        { Bounds = new(0, 0, 30, 16), Content = new TableLayoutContent { RepeatHeader = true, HeaderRowCount = 1, Rows = [new() { Height = 8, Cells = [new() { Text = "头" }] },
            new() { Height = 8, Cells = [new() { Text = "值" }] }] } }] }] }] };
        using ZipArchive zip = Open(await ExportAsync(null, layout)); Assert.Null(zip.GetEntry("settings.xml"));
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        Assert.Single(Xml(zip, "content.xml").Descendants(table + "table-header-rows"));
    }

    /// <summary>逐表取消不能掩盖无效的统一参数；所有参数契约都在内容规划前验证。</summary>
    [Fact]
    public async Task InvalidUniformCountIsRejectedEvenWhenOverridden()
    {
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ExportAsync(new OdsExportOptions
        { FrozenRowCount = -1, WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions> { [1] = new() } }));
        Assert.Equal("FrozenRowCount", error.ParamName);
    }

    /// <summary>统一或逐表计数越界均在写出前报告准确轴路径，不能因为该表未使用而忽略。</summary>
    /// <param name="rows">待验证行数。</param>
    /// <param name="columns">待验证列数。</param>
    /// <param name="overrideSheet">是否写在逐表条目中。</param>
    /// <param name="property">异常轴名。</param>
    [Theory]
    [InlineData(-1, 0, false, "FrozenRowCount")] [InlineData(1048576, 0, false, "FrozenRowCount")]
    [InlineData(0, -1, false, "FrozenColumnCount")] [InlineData(0, 16384, false, "FrozenColumnCount")]
    [InlineData(-1, 0, true, "FrozenRowCount")] [InlineData(1048576, 0, true, "FrozenRowCount")]
    [InlineData(0, -1, true, "FrozenColumnCount")] [InlineData(0, 16384, true, "FrozenColumnCount")]
    public async Task InvalidCountsPreserveStream(int rows, int columns, bool overrideSheet, string property)
    {
        using Report report = await PreparedAsync(); using MemoryStream output = new(); output.WriteByte(42);
        OdsExportOptions options = overrideSheet ? new() { WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions> { [1] = new() { FrozenRowCount = rows, FrozenColumnCount = columns } } }
            : new() { FrozenRowCount = rows, FrozenColumnCount = columns };
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.ExportAsync(RenderFormat.Ods, output, options, default));
        Assert.Equal(overrideSheet ? "WorksheetFreezePanes[1]." + property : property, error.ParamName);
        Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>不存在的序号和空条目不能静默吞掉，正式文件出口保持已有内容。</summary>
    /// <param name="number">无效序号，1用于空条目。</param>
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(2)] [InlineData(int.MaxValue)] [InlineData(1)]
    public async Task InvalidWorksheetEntryPreservesFile(int number)
    {
        using Report report = await PreparedAsync(); string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-freeze-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old");
            OdsExportOptions options = new() { WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions> { [number] = number == 1 ? null! : new() } };
            var error = await Assert.ThrowsAnyAsync<ArgumentException>(() => report.ExportAsync(RenderFormat.Ods, path, options, default));
            Assert.Equal("WorksheetFreezePanes", error.ParamName); Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>单次参数经正式Report入口传到产物，不残留到旧调用，不修改准备快照；预取消不写流。</summary>
    [Fact]
    public async Task FormalReportOptionsDoNotPersistAndCancellationPreservesTarget()
    {
        using Report report = await PreparedAsync(); var snapshot = report.PreparedPages; using MemoryStream output = new();
        await report.ExportAsync(RenderFormat.Ods, output, new OdsExportOptions { FrozenRowCount = 2, FrozenColumnCount = 1 }, default);
        using (ZipArchive zip = Open(output.ToArray())) AssertSetting(Sheet(zip, "Page1"), "HorizontalSplitPosition", "int", 1);
        using (ZipArchive zip = Open((await report.RenderPreparedAsync(RenderFormat.Ods)).Content)) Assert.Null(zip.GetEntry("settings.xml"));
        Assert.Same(snapshot, report.PreparedPages);
        using CancellationTokenSource canceled = new(); canceled.Cancel(); using MemoryStream untouched = new(); untouched.WriteByte(42);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.ExportAsync(RenderFormat.Ods, untouched, new OdsExportOptions { FrozenRowCount = 2 }, canceled.Token));
        Assert.Equal(new byte[] { 42 }, untouched.ToArray());
    }

    /// <summary>正式默认渲染服务处理小型合成布局，不依赖Office或外部数据。</summary>
    private static async Task<byte[]> ExportAsync(object? options, ReportLayoutDocument? layout = null) => (await ReportRenderServiceFactory.CreateDefault().RenderAsync(new()
    { Format = RenderFormat.Ods, FormatOptions = options, LayoutDocument = layout ?? new() { Pages = [new() { Bands = [new() { Components = [new()
        { Bounds = new(0, 0, 30, 8), Content = new TextLayoutContent { Text = "冻结视图合成" } }] }] }] } })).Content;

    /// <summary>打开实际归档，并把流生命周期交给ZIP。</summary>
    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes));

    /// <summary>加载实际XML部件，缺失视为产物断言失败。</summary>
    private static XDocument Xml(ZipArchive zip, string part)
    {
        Assert.NotNull(zip.GetEntry(part)); using Stream input = zip.GetEntry(part)!.Open(); return XDocument.Load(input);
    }

    /// <summary>通过实际工作表名定位Calc命名视图映射。</summary>
    private static XElement Sheet(ZipArchive zip, string name) => Xml(zip, "settings.xml").Descendants(Config + "config-item-map-named")
        .Single(e => e.Attribute(Config + "name")?.Value == "Tables").Elements(Config + "config-item-map-entry").Single(e => e.Attribute(Config + "name")?.Value == name);

    /// <summary>同时检查设置类型和值，避免可解析XML却不能被Calc读取的字符串计数。</summary>
    private static void AssertSetting(XElement entry, string name, string type, int value)
    {
        XElement setting = entry.Elements(Config + "config-item").Single(e => e.Attribute(Config + "name")?.Value == name);
        Assert.Equal(type, setting.Attribute(Config + "type")?.Value); Assert.Equal(value.ToString(System.Globalization.CultureInfo.InvariantCulture), setting.Value);
    }

    /// <summary>从正式准备格式加载合成快照。</summary>
    private static async Task<Report> PreparedAsync()
    {
        Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage><DataBand><TextObject Text='合成'/></DataBand></ReportPage></pages></preparedreport>"));
        await report.LoadPreparedAsync(input); return report;
    }
}
