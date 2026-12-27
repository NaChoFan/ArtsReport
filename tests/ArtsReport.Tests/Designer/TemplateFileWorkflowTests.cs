using ArtsReport.Tests.Export.Excel;
using System.Reflection;
using System.Text;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证生产文件处理入口，不依赖本机文件选择框或实际覆盖用户文件。</summary>
public sealed class TemplateFileWorkflowTests
{
    /// <summary>兼容导出接口依旧支持双轴冻结位置，越界后应清空旧结果。</summary>
    [Fact]
    public async Task FreezeOptionsReachWorkbook()
    {
        DesignerState state = new();
        state.AddText();
        await state.ExportXlsxDataUrlAsync(false, false, false, 2, 3);
        Assert.Null(state.ErrorMessage);
        string url = Assert.IsType<string>(state.XlsxDataUrl);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(Convert.FromBase64String(url.Split(',')[1])));
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var pane = System.Xml.Linq.XDocument.Load(sheet).Descendants().Single(x => x.Name.LocalName == "pane");
        Assert.Equal("D3", pane.Attribute("topLeftCell")?.Value);
        Assert.Equal("3", pane.Attribute("xSplit")?.Value);
        Assert.Equal("2", pane.Attribute("ySplit")?.Value);
        await state.ExportXlsxDataUrlAsync(false, false, false, 2, 16384);
        Assert.NotNull(state.ErrorMessage);
        Assert.True(string.IsNullOrEmpty(state.XlsxDataUrl));
    }

    /// <summary>设计器生成真实的文档和表格，修改后使旧链接失效。</summary>
    [Theory]
    [InlineData("Ods", "PK")]
    [InlineData("Odt", "PK")]
    [InlineData("Rtf", "{\\rtf")]
    [InlineData("Xml", "<?xml")]
    public async Task AdditionalFormatsGenerateFiles(string format, string signature)
    {
        DesignerState state = new();
        state.AddText();
        await (format switch
        {
            "Ods" => state.ExportOdsDataUrlAsync(new OdsExportOptions()),
            "Odt" => state.ExportOdtDataUrlAsync(),
            "Rtf" => state.ExportRtfDataUrlAsync(),
            "Xml" => state.ExportXmlDataUrlAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        });
        Assert.Null(state.ErrorMessage);
        var link = typeof(DesignerState).GetProperty(format + "DataUrl", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string url = Assert.IsType<string>(link.GetValue(state));
        Assert.StartsWith(signature, Encoding.UTF8.GetString(Convert.FromBase64String(url.Split(',')[1])).TrimStart('\uFEFF'));
        state.AddText();
        Assert.Null(link.GetValue(state));
    }

    /// <summary>新增列头、数据头尾和列尾按版式顺序进入模板，并可撤销。</summary>
    [Fact]
    public async Task DesignerInsertsHeadersAndFootersInLayoutOrder()
    {
        DesignerState state = new();
        foreach (var kind in new[] { "ColumnFooter", "DataFooter", "ColumnHeader", "DataHeader" })
            state.AddBand(Enum.Parse<ArtsReport.Core.ReportBandKind>(kind));
        Assert.Equal("PageHeader,ColumnHeader,DataHeader,Data,DataFooter,ColumnFooter,PageFooter",
            string.Join(",", state.SelectedPage!.Bands.Select(item => item.Kind)));
        await state.UndoAsync();
        Assert.DoesNotContain(state.SelectedPage!.Bands, item => item.Kind.ToString() == "DataHeader");
    }

    /// <summary>检查属性检查器的真实编辑事务、预览和撤销，不修改原始模板文件。</summary>
    [Fact]
    public async Task PropertyEditorPreservesNavigationAndWatermarkAcrossUndo()
    {
        DesignerState state = new();
        state.AddText();
        var inspector = new PropertyInspector();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        var component = state.SelectedComponent!;
        var page = state.SelectedPage!;
        typeof(PropertyInspector).GetMethod("ChangeLinkKind", flags)!.Invoke(inspector,
            [component, new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Url" }]);
        component.Hyperlink!.Value = "https://example.org/invoice";
        typeof(PropertyInspector).GetMethod("ToggleWatermark", flags)!.Invoke(inspector, [page, true]);
        page.Watermark!.Text = "DRAFT";
        state.MarkChanged();
        string html = await state.PreviewHtmlAsync();
        Assert.Contains("https://example.org/invoice", html);
        Assert.Contains("DRAFT", html);
        await state.UndoAsync();
        Assert.Null(state.SelectedPage!.Watermark);
        await state.RedoAsync();
        Assert.Equal("DRAFT", state.SelectedPage!.Watermark?.Text);
    }

    /// <summary>编辑后不能继续下载旧报表，过期的预览也不能挡住画布。</summary>
    [Fact]
    public async Task EditingClearsExistingDownloadsAndHtmlPreview()
    {
        DesignerState state = new();
        state.AddText();
        DesignerShell shell = CreateShell(state);
        await Call(shell, "PreviewHtmlAsync");
        await state.ExportXlsxDataUrlAsync();
        Assert.NotEmpty(state.PreviewHtml!);
        Assert.NotEmpty(state.XlsxDataUrl!);
        state.AddText();
        Assert.Null(state.PreviewHtml);
        Assert.Null(state.XlsxDataUrl);
    }

    /// <summary>返回设计后，兼容导出接口不能重开预览，也不能改变模板文件名。</summary>
    [Fact]
    public async Task ClosingPreviewPreservesCanvasAndTemplateName()
    {
        DesignerState state = new();
        state.AddText();
        DesignerShell shell = CreateShell(state);
        Set(shell, "_templateFileName", "季度.采购.artsreport.json");
        await Call(shell, "PreviewHtmlAsync");
        var preview = typeof(DesignerShell).GetProperty("HasPreview", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.True((bool)preview.GetValue(shell)!);
        typeof(DesignerShell).GetMethod("ClosePreview", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(shell, null);
        await state.ExportCsvDataUrlAsync();
        Assert.False((bool)preview.GetValue(shell)!);
        Assert.Equal("季度.采购.artsreport.json", Get(shell, "_templateFileName"));
    }

    /// <summary>打开报表设置弹窗保持当前画布页面；若从结构树切到报表根节点后仍能通过页面设置回到原页面。</summary>
    [Fact]
    public async Task SettingsCanReturnToTheCurrentPage()
    {
        DesignerState state = new();
        state.AddPage();
        var page = state.SelectedPage;
        DesignerShell shell = CreateShell(state);
        await Call(shell, "OpenSettingsAsync", false);
        Assert.Same(page, state.SelectedPage);
        state.SelectReport();
        Assert.Null(state.SelectedPage);
        await Call(shell, "OpenSettingsAsync", true);
        Assert.Same(page, state.SelectedPage);
    }

    /// <summary>从设计器导出两张工作表，第二张单独覆盖。越界失败时不能继续下载上次文件。</summary>
    [Theory]
    [InlineData("Ods")]
    [InlineData("Xlsx")]
    public async Task SpreadsheetOptionsOverrideSecondSheetOnly(string format)
    {
        DesignerState state = new();
        state.AddText();
        state.AddPage();
        state.AddBand(ArtsReport.Core.ReportBandKind.Data);
        state.AddText();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Task<string> ExportAsync(int number) => format == "Xlsx"
            ? state.ExportXlsxDataUrlAsync(false, false, false, 2, 3, new Dictionary<int, XlsxFreezePaneOptions>
            {
                [number] = new() { FrozenRowCount = 4, FrozenColumnCount = 1 },
            })
            : state.ExportOdsDataUrlAsync(new OdsExportOptions
            {
                FrozenRowCount = 2,
                FrozenColumnCount = 3,
                WorksheetFreezePanes = new Dictionary<int, OdsFreezePaneOptions>
                {
                    [number] = new() { FrozenRowCount = 4, FrozenColumnCount = 1 },
                },
            });
        await ExportAsync(2);
        Assert.Null(state.ErrorMessage);
        var link = typeof(DesignerState).GetProperty(format + "DataUrl", flags | BindingFlags.Public)!;
        string url = Assert.IsType<string>(link.GetValue(state));
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(Convert.FromBase64String(url.Split(',')[1])));
        System.Xml.Linq.XDocument ReadPart(string path)
        {
            using var stream = zip.GetEntry(path)!.Open();
            return System.Xml.Linq.XDocument.Load(stream);
        }
        if (format == "Xlsx")
        {
            string? Origin(int number) => ReadPart($"xl/worksheets/sheet{number}.xml").Descendants()
                .Single(x => x.Name.LocalName == "pane").Attribute("topLeftCell")?.Value;
            Assert.Equal("D3", Origin(1));
            Assert.Equal("B5", Origin(2));
        }
        else
        {
            var settings = ReadPart("settings.xml");
            string[] Values(string name) => settings.Descendants().Where(x => x.Attributes()
                .Any(a => a.Name.LocalName == "name" && a.Value == name)).Select(x => x.Value).ToArray();
            Assert.Equal(new[] { "2", "4" }, Values("VerticalSplitPosition"));
            Assert.Equal(new[] { "3", "1" }, Values("HorizontalSplitPosition"));
        }
        await ExportAsync(3);
        Assert.NotNull(state.ErrorMessage);
        Assert.True(string.IsNullOrEmpty((string?)link.GetValue(state)));
    }

    /// <summary>嵌入图片在预览中使用原始 PNG 字节，拒绝超限输入并支持撤销。</summary>
    [Fact]
    public async Task InspectorEmbedsWatermarkAndSkipsOversizedFiles()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        DesignerState state = new();
        state.AddText();
        var page = state.SelectedPage!;
        state.SelectPage(page);
        var mark = page.Watermark = new() { Enabled = true, ImageTransparency = 0.25 };
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var inspector = new PropertyInspector();
        typeof(PropertyInspector).GetProperty("State", flags)!.SetValue(inspector, state);
        typeof(PropertyInspector).GetProperty("JS", flags)!.SetValue(inspector, new ConfirmJavaScript(true));
        Task Load(IBrowserFile file) => (Task)typeof(PropertyInspector).GetMethod("LoadWatermarkImageAsync", flags)!
            .Invoke(inspector, [mark, new InputFileChangeEventArgs([file])])!;
        await Load(new TestFile("logo.png", "") { Binary = Convert.FromBase64String(png), Size = Convert.FromBase64String(png).Length });
        Assert.Equal(png, mark.ImageBase64);
        string html = await state.PreviewHtmlAsync();
        Assert.Contains("opacity:0.75", html);
        Assert.Contains("data:image/png;base64,", html);
        var huge = new TestFile("big.png", "") { Size = 9 * 1024 * 1024 };
        await Load(huge);
        Assert.False(huge.WasRead);
        Assert.Equal(png, mark.ImageBase64);
        await state.UndoAsync();
        Assert.Null(state.SelectedPage!.Watermark!.ImageBase64);
    }

    /// <summary>首次预览和重新预览失败时都要恢复画布，不能用空面板遮挡错误信息。</summary>
    [Fact]
    public async Task FailedPreviewDoesNotOpenEmptyPanel()
    {
        var measurer = new DesignerExportAttemptTests.TogglePreparation { Fail = true };
        DesignerState state = new(measurer); state.AddText(); DesignerShell shell = CreateShell(state);
        await Call(shell, "PreviewHtmlAsync"); Assert.NotNull(state.ErrorMessage); Assert.False((bool)Get(shell, "_showPreviewPanel")!);
        measurer.Fail = false; await Call(shell, "PreviewHtmlAsync"); Assert.Null(state.ErrorMessage); Assert.True((bool)Get(shell, "_showPreviewPanel")!);
        measurer.Fail = true; await Call(shell, "PreviewHtmlAsync"); Assert.NotNull(state.ErrorMessage); Assert.False((bool)Get(shell, "_showPreviewPanel")!);
        Assert.False(state.IsBusy); Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>兼容导出接口失败后不能留下上次成功的 XLSX 链接或改变设计器状态。</summary>
    [Fact]
    public async Task FailedXlsxClearsPreviousDownload()
    {
        DesignerState state = new(); state.AddRichText();
        var rich = Assert.IsType<ArtsReport.Core.RichTextObject>(state.SelectedComponent);
        rich.IsRtf = true; rich.IsHtml = false; rich.Content = @"{\rtf1{\colortbl;\red255\green255\blue0;}\highlight1 retained}";
        bool dirty = state.HasUnsavedChanges;
        await state.ExportXlsxDataUrlAsync(); Assert.NotNull(state.ErrorMessage);
        await state.ExportXlsxDataUrlAsync(false, false, true);
        Assert.NotEmpty(state.XlsxDataUrl!);
        await state.ExportXlsxDataUrlAsync(); Assert.NotNull(state.ErrorMessage);
        Assert.True(string.IsNullOrEmpty(state.XlsxDataUrl));
        Assert.Equal(dirty, state.HasUnsavedChanges); Assert.Contains("retained", rich.Content); Assert.False(state.IsBusy);
    }

    /// <summary>兼容接口将富文本框选项传给导出器，保留模板编辑状态并明确提示原生单元格边界。</summary>
    [Fact]
    public async Task RichTextDrawingFlagReachesExporter()
    {
        DesignerState state = new(); state.AddRichText();
        var rich = Assert.IsType<ArtsReport.Core.RichTextObject>(state.SelectedComponent);
        rich.IsRtf = true; rich.IsHtml = false; rich.Content = @"{\rtf1{\colortbl;\red255\green255\blue0;}\highlight1 ribbon}";
        string original = rich.Content; bool dirty = state.HasUnsavedChanges;
        await state.ExportXlsxDataUrlAsync(false, false, true);
        Assert.Null(state.ErrorMessage);
        Assert.Equal(dirty, state.HasUnsavedChanges); Assert.Equal(original, rich.Content);
        Assert.Contains("不产生对应原生单元格值", state.StatusMessage);
        string url = Assert.IsType<string>(state.XlsxDataUrl); var bytes = Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]); XlsxSchemaValidationTests.AssertValid(bytes);
        using System.IO.Compression.ZipArchive zip = new(new MemoryStream(bytes));
        using var stream = zip.GetEntry("xl/drawings/drawing1.xml")!.Open(); var drawing = System.Xml.Linq.XDocument.Load(stream);
        Assert.Single(drawing.Descendants(System.Xml.Linq.XName.Get("highlight", "http://schemas.openxmlformats.org/drawingml/2006/main")));
    }

    /// <summary>模板源码打开事件将本次恢复开关交给导入器，不要求用户改写FRX单元格。</summary>
    [Fact]
    public async Task FrxDefaultPaddingFlagReachesTemplateOpen()
    {
        DesignerState state = new(); DesignerShell shell = CreateShell(state);
        Set(shell, "_restoreNativeCellPadding", true); Set(shell, "_templateFileName", "native.frx");
        Set(shell, "_templateContent", "<Report><ReportPage><ReportTitleBand><TableObject><TableRow><TableCell Text='native'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>");
        await Call(shell, "OpenTemplateAsync"); Assert.Null(state.ErrorMessage);
        var table = Assert.IsType<ArtsReport.Core.TableObject>(state.Report.Pages[0].Bands[0].Components[0]);
        Assert.NotNull(table.Rows[0].Cells[0].Padding); Assert.Equal(2 / 3.78, table.Rows[0].Cells[0].Padding!.Left, 9);
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>留白选项进入导出策略后，快照原文与模板状态保持不变。</summary>
    [Fact]
    public async Task XlsxPaddingSnapshotFlagReachesExporter()
    {
        DesignerState state = new(); state.AddTable();
        var table = Assert.IsType<ArtsReport.Core.TableObject>(state.SelectedComponent);
        var cell = table.Rows[0].Cells[0]; cell.Padding = new(); cell.Text = "snapshot";
        bool dirty = state.HasUnsavedChanges;
        await state.ExportXlsxDataUrlAsync(false, true);
        Assert.Null(state.ErrorMessage);
        Assert.Equal(dirty, state.HasUnsavedChanges); Assert.Equal("snapshot", cell.Text); Assert.Equal(0, cell.Padding.Left);
        Assert.Contains("快照", state.StatusMessage);
        string url = Assert.IsType<string>(state.XlsxDataUrl);
        XlsxSchemaValidationTests.AssertValid(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]));
    }

    /// <summary>兼容接口的两种打印策略均不能把导出选项写入模板的撤销历史。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XlsxExportPreservesUndoHistory(bool fitToPage)
    {
        DesignerState state = new();
        await state.ExportXlsxDataUrlAsync(fitToPage);
        Assert.Null(state.ErrorMessage);
        Assert.False(state.CanUndo);
        Assert.False(state.HasUnsavedChanges);
        string url = Assert.IsType<string>(state.XlsxDataUrl);
        XlsxSchemaValidationTests.AssertPrintPolicy(
            Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]), fitToPage);
    }

    /// <summary>三种下载格式必须能够重新打开，并且内存生成不能假称已落盘。</summary>
    [Theory]
    [InlineData("月报.artsreport.json")]
    [InlineData("月报.artsreport.xml")]
    [InlineData("月报.frx")]
    public async Task DownloadSnapshotRoundTrips(string name)
    {
        DesignerState state = new();
        state.AddText();
        DesignerShell shell = CreateShell(state);
        Set(shell, "_templateFileName", name);
        await Call(shell, "DownloadTemplateAsync");
        string url = (string)Get(shell, "_templateDownloadUrl")!;
        string content = Encoding.UTF8.GetString(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]));
        Assert.True(state.HasUnsavedChanges);
        DesignerState loaded = new();
        await loaded.OpenTemplateAsync(content, name);
        Assert.Null(loaded.ErrorMessage);
        Assert.Equal(state.Report.Pages[0].Bands.Sum(band => band.Components.Count),
            loaded.Report.Pages[0].Bands.Sum(band => band.Components.Count));
    }

    /// <summary>用户取消替换不能读取文件或丢失编辑内容。</summary>
    [Fact]
    public async Task CancelOpenPreservesDocument()
    {
        DesignerState state = new();
        state.AddText();
        var original = state.Report;
        DesignerShell shell = CreateShell(state, confirm: false);
        TestFile file = new("test.json", "{}");
        await Call(shell, "OpenLocalFileAsync", new InputFileChangeEventArgs([file]));
        Assert.Same(original, state.Report);
        Assert.False(file.WasRead);
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>失败的解析必须保留当前模型、选择和脏状态。</summary>
    [Fact]
    public async Task InvalidFilePreservesDocument()
    {
        DesignerState state = new();
        state.AddText();
        var original = state.Report;
        var selected = state.SelectedComponent;
        DesignerShell shell = CreateShell(state);
        await Call(shell, "OpenLocalFileAsync", new InputFileChangeEventArgs([new TestFile("test.json", "invalid")]));
        Assert.Same(original, state.Report);
        Assert.Same(selected, state.SelectedComponent);
        Assert.True(state.HasUnsavedChanges);
        Assert.Contains("失败", state.StatusMessage ?? string.Empty);
    }

    /// <summary>超大模板在打开读取流之前拒绝，防止浏览器内存无界增长。</summary>
    [Fact]
    public async Task OversizedFileIsNotRead()
    {
        DesignerState state = new();
        DesignerShell shell = CreateShell(state);
        TestFile file = new("large.frx", "") { Size = 21 * 1024 * 1024 };
        await Call(shell, "OpenLocalFileAsync", new InputFileChangeEventArgs([file]));
        Assert.False(file.WasRead);
        Assert.Contains("20 MB", state.StatusMessage ?? string.Empty);
    }

    /// <summary>通过实际文件读取处理器加载成功后同步文件名并清除旧下载快照。</summary>
    [Fact]
    public async Task LocalOpenUpdatesFileIdentity()
    {
        DesignerState source = new();
        source.AddText();
        string content = await source.SaveJsonAsync();
        DesignerState state = new();
        DesignerShell shell = CreateShell(state);
        Set(shell, "_templateDownloadUrl", "old-snapshot");
        await Call(shell, "OpenLocalFileAsync", new InputFileChangeEventArgs([new TestFile("中文.json", content)]));
        Assert.Null(state.ErrorMessage);
        Assert.False(state.HasUnsavedChanges);
        Assert.Equal("中文.json", Get(shell, "_templateFileName"));
        Assert.Null(Get(shell, "_templateDownloadUrl"));
    }

    /// <summary>新建也必须经过未保存确认，不能只有打开受到保护。</summary>
    [Fact]
    public async Task CancelNewPreservesDocument()
    {
        DesignerState state = new();
        state.AddText();
        var original = state.Report;
        await Call(CreateShell(state, confirm: false), "NewReportAsync");
        Assert.Same(original, state.Report);
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>采用最终文件名生成 XML，重复保存复用授权句柄，新建后不再指向旧文件。</summary>
    [Fact]
    public async Task SystemSaveUsesFinalExtensionAndReusesTarget()
    {
        DesignerState state = new();
        state.AddText();
        FileJavaScript script = new();
        DesignerShell shell = CreateShell(state, script: script);
        await Call(shell, "SaveFileAsync", false);
        Assert.False(state.HasUnsavedChanges);
        Assert.StartsWith("<?xml", script.Content);
        Assert.Equal("saved.xml", Get(shell, "_templateFileName"));
        Assert.Contains("saved.xml", state.StatusMessage ?? string.Empty);
        state.AddText();
        Assert.DoesNotContain("saved.xml", state.StatusMessage ?? string.Empty);
        await Call(shell, "SaveFileAsync", false);
        Assert.Equal(1, script.ChooseCount);
        Assert.Equal(2, script.WriteCount);
        await Call(shell, "NewReportAsync");
        Assert.Null(Get(shell, "_saveTargetId"));
        Assert.Equal(1, script.ReleaseCount);
    }

    /// <summary>取消另存为必须保留原保存目标，随后普通保存仍写回原文件。</summary>
    [Fact]
    public async Task CancelSaveAsPreservesPreviousTarget()
    {
        DesignerState state = new();
        state.AddText();
        FileJavaScript script = new();
        DesignerShell shell = CreateShell(state, script: script);
        await Call(shell, "SaveFileAsync", false);
        state.AddText();
        script.Status = "cancelled";
        await Call(shell, "SaveFileAsync", true);
        Assert.True(state.HasUnsavedChanges);
        Assert.Equal("target", Get(shell, "_saveTargetId"));
        Assert.Equal(1, script.WriteCount);
        await Call(shell, "SaveFileAsync", false);
        Assert.False(state.HasUnsavedChanges);
        Assert.Equal(2, script.WriteCount);
    }

    /// <summary>写入失败保留未保存状态且释放未提交的新句柄；不支持环境不得尝试写入。</summary>
    [Theory]
    [InlineData("selected", true)]
    [InlineData("unsupported", false)]
    public async Task FailedOrUnsupportedSavePreservesEdits(string status, bool failWrite)
    {
        DesignerState state = new();
        state.AddText();
        FileJavaScript script = new() { Status = status, FailWrite = failWrite };
        DesignerShell shell = CreateShell(state, script: script);
        await Call(shell, "SaveFileAsync", false);
        Assert.True(state.HasUnsavedChanges);
        Assert.Null(Get(shell, "_saveTargetId"));
        Assert.False((bool)Get(shell, "_fileOperationBusy")!);
        Assert.Equal(failWrite ? 1 : 0, script.ReleaseCount);
        Assert.Equal(failWrite ? 1 : 0, script.WriteCount);
    }

    /// <summary>草稿恢复必须解除已授权旧文件；取消恢复则保持当前文件绑定和模型。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DraftRestoreRespectsConfirmationAndFileOwnership(bool confirm)
    {
        DesignerState state = new();
        state.AddText();
        FileJavaScript script = new();
        DesignerShell shell = CreateShell(state, script: script);
        await Call(shell, "SaveFileAsync", false);
        await Call(shell, "SaveRecoveryDraftAsync");
        Assert.False(state.HasUnsavedChanges);
        state.AddText();
        var original = state.Report;
        script.ConfirmResult = confirm;
        await Call(shell, "RestoreRecoveryDraftAsync");
        Assert.True(state.HasUnsavedChanges);
        if (confirm)
        {
            Assert.NotSame(original, state.Report);
            Assert.Null(Get(shell, "_saveTargetId"));
            Assert.Equal("saved.xml", Get(shell, "_templateFileName"));
            Assert.Equal(1, state.Report.Pages[0].Bands.Sum(band => band.Components.Count));
        }
        else
        {
            Assert.Same(original, state.Report);
            Assert.Equal("target", Get(shell, "_saveTargetId"));
        }
    }

    private static DesignerShell CreateShell(DesignerState state, bool confirm = true, IJSRuntime? script = null)
    {
        DesignerShell shell = new();
        typeof(DesignerShell).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, state);
        typeof(DesignerShell).GetProperty("JavaScript", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, script ?? new ConfirmJavaScript(confirm));
        return shell;
    }

    private static object? Get(DesignerShell shell, string name) => typeof(DesignerShell).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell);
    private static void Set(DesignerShell shell, string name, object value) => typeof(DesignerShell).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, value);
    private static Task Call(DesignerShell shell, string name, params object[] args) => (Task)typeof(DesignerShell).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shell, args)!;

    private sealed class ConfirmJavaScript(bool result) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult((TValue)(object)result);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }

    private sealed class FileJavaScript : IJSRuntime
    {
        public string Status { get; set; } = "selected";
        public bool FailWrite { get; init; }
        public bool ConfirmResult { get; set; } = true;
        private DesignerShell.RecoveryDraft? _draft;
        public int ChooseCount { get; private set; }
        public int WriteCount { get; private set; }
        public int ReleaseCount { get; private set; }
        public string Content { get; private set; } = string.Empty;
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "artsReportFiles.choose")
            {
                ChooseCount++;
                return ValueTask.FromResult((TValue)(object)new DesignerShell.SaveTarget { Status = Status, Id = "target", Name = "saved.xml" });
            }
            if (identifier == "artsReportFiles.write")
            {
                WriteCount++;
                if (FailWrite) throw new JSException("磁盘空间不足");
                Content = (string)args![1]!;
            }
            if (identifier == "artsReportFiles.release") ReleaseCount++;
            if (identifier == "confirm") return ValueTask.FromResult((TValue)(object)ConfirmResult);
            if (identifier == "artsReportFiles.saveDraft")
                _draft = new DesignerShell.RecoveryDraft { Content = (string)args![0]!, FileName = (string)args[1]! };
            if (identifier == "artsReportFiles.loadDraft") return ValueTask.FromResult((TValue)(object)_draft!);
            return ValueTask.FromResult(default(TValue)!);
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }

    private sealed class TestFile(string name, string content) : IBrowserFile
    {
        public string Name => name;
        public DateTimeOffset LastModified => DateTimeOffset.MinValue;
        public byte[]? Binary { get; init; }
        public long Size { get; init; } = Encoding.UTF8.GetByteCount(content);
        public string ContentType => "application/octet-stream";
        public bool WasRead { get; private set; }
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
        {
            WasRead = true;
            return new MemoryStream(Binary ?? Encoding.UTF8.GetBytes(content));
        }
    }
}
