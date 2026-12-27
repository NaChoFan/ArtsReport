using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer;

/// <summary>临时数据进入正式设计器预览，但不能进入模板/草稿；撤销授权及晚到结果必须失败关闭。</summary>
public sealed class DesignerPreviewDataTests
{
    private const string Template = """{"name":"受控预览","parameters":[{"name":"Title","defaultValue":"默认标题"}],"dataSources":[{"name":"Rows","kind":"Sql","source":"不得连接","query":"不得执行","fields":[{"name":"Name"}]}],"pages":[{"bands":[{"kind":"Data","height":30,"dataSourceName":"Rows","components":[{"$type":"text","width":60,"height":8,"expression":"[Fields.Name]"},{"$type":"text","top":10,"width":60,"height":8,"expression":"[Parameters.Title]"}]}]}]}""";
    private const string Data = """{"version":1,"dataSources":{"Rows":[{"Name":"TEMP_ONLY_NAME"}]},"parameters":{"Title":"TEMP_ONLY_TITLE"}}""";

    private static async Task<DesignerState> CreateAsync(IReportTextMeasurer? measurer = null)
    {
        DesignerState state = new(measurer);
        await state.OpenTemplateAsync(Template, "report.json");
        Assert.Null(state.ErrorMessage);
        return state;
    }

    /// <summary>模板及数据同批预检后才发布，新报告的第一条状态通知即具备正确授权。</summary>
    [Fact]
    public async Task AtomicOpenPublishesPairedDataWithoutSavingValues()
    {
        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(Template, "report.json", Data);
        Assert.Null(state.ErrorMessage);
        Assert.True(state.RequiresPreviewData);
        Assert.False(state.HasUnsavedChanges);
        Assert.Contains("TEMP_ONLY_NAME", await state.PreviewHtmlAsync());
        Assert.DoesNotContain("TEMP_ONLY", await state.CaptureSavePointAsync());
    }

    /// <summary>坏模板或坏数据不得先切换文档、保存点、scope或旧临时授权。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AtomicOpenFailurePreservesPreviousDocumentAndData(bool badTemplate)
    {
        var state = await CreateAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        var report = state.Report;
        string scope = state.PreviewDataScope;
        string snapshot = await state.CaptureSavePointAsync();
        await state.OpenTemplateWithPreviewDataAsync(badTemplate ? "bad" : Template, "report.json", badTemplate ? Data : "bad");
        Assert.NotNull(state.ErrorMessage);
        Assert.Same(report, state.Report);
        Assert.Equal(scope, state.PreviewDataScope);
        Assert.Equal(snapshot, await state.CaptureSavePointAsync());
        Assert.Contains("TEMP_ONLY_NAME", await state.PreviewHtmlAsync());
    }

    /// <summary>真实WASM状态准备/HTML渲染消费临时行与参数，模板内容及保存点保持不变。</summary>
    [Fact]
    public async Task SessionDataReachesPreviewButNotTemplateOrSavePoint()
    {
        var state = await CreateAsync();
        string before = await state.CaptureSavePointAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        Assert.False(state.HasUnsavedChanges);
        string html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("TEMP_ONLY_NAME", html);
        Assert.Contains("TEMP_ONLY_TITLE", html);
        string saved = await state.CaptureSavePointAsync();
        Assert.Equal(before, saved);
        Assert.DoesNotContain("TEMP_ONLY", saved);
        Assert.Equal("不得执行", state.Report.DataSources[0].Query);
    }

    /// <summary>新坏批次先撤下旧数据及输出，后续预览锁定而非复用旧行或尝试SQL。</summary>
    [Fact]
    public async Task BadReplacementRevokesPreviousOutputAndBlocksFallback()
    {
        var state = await CreateAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        Assert.Contains("TEMP_ONLY", await state.PreviewHtmlAsync());
        Assert.False(await state.ApplyPreviewDataAsync("bad-json"));
        Assert.Null(state.PreviewHtml);
        Assert.True(state.RequiresPreviewData);
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.Contains("授权已失效", state.ErrorMessage);
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        Assert.Contains("TEMP_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>同名新源不是原授权对象；删除重建不能凭名字复活旧业务行。</summary>
    [Fact]
    public async Task SameNameReplacementCannotBorrowOldSourceData()
    {
        var state = await CreateAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        state.Report.DataSources[0] = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql };
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.Contains("授权已失效", state.ErrorMessage);
    }

    /// <summary>撤销快照不保存业务数据；回到受控文档时需重新提供数据，不回退原Source。</summary>
    [Fact]
    public async Task UndoRequiresFreshAuthorizationInsteadOfRestoringData()
    {
        var state = await CreateAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        state.SelectBand(state.Report.Pages[0].Bands[0]);
        state.AddText();
        await state.UndoAsync();
        Assert.True(state.RequiresPreviewData);
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.Contains("授权已失效", state.ErrorMessage);
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        Assert.Contains("TEMP_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>回到授权之前的编辑快照也保持受控模式，不能借撤销逃回原始SQL来源。</summary>
    [Fact]
    public async Task SnapshotBeforeAuthorizationCannotDisableControlledMode()
    {
        var state = await CreateAsync();
        state.SelectBand(state.Report.Pages[0].Bands[0]);
        state.AddText();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        await state.UndoAsync();
        Assert.True(state.RequiresPreviewData);
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        Assert.Contains("授权已失效", state.ErrorMessage);
    }

    /// <summary>明确打开另一文档释放会话，新文档不携带旧业务值。</summary>
    [Fact]
    public async Task NewTemplateDoesNotInheritPreviousSession()
    {
        var state = await CreateAsync();
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        await state.OpenTemplateAsync("{\"name\":\"另一个模板\",\"pages\":[{}]}", "report.json");
        Assert.False(state.RequiresPreviewData);
        Assert.DoesNotContain("TEMP_ONLY", await state.CaptureSavePointAsync());
        Assert.DoesNotContain("TEMP_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>旧文档迟到数据即使源名相同也在解析前拒绝，不清当前文档已接收的数据或预览。</summary>
    [Fact]
    public async Task StaleHostMessageCannotOverwriteNewDocumentSession()
    {
        var state = await CreateAsync();
        string previous = state.PreviewDataScope;
        await state.OpenTemplateAsync(Template, "another.json");
        Assert.NotEqual(previous, state.PreviewDataScope);
        Assert.True(await state.ApplyPreviewDataAsync(Data, state.PreviewDataScope));
        string html = await state.PreviewHtmlAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.ApplyPreviewDataAsync("bad-json", previous));
        Assert.Equal(html, state.PreviewHtml);
        Assert.Contains("TEMP_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>布局开始后撤销授权，所有格式的迟到结果均不得重新显示/成为下载链接。</summary>
    [Theory]
    [InlineData("HTML")]
    [InlineData("PDF")]
    [InlineData("XLSX")]
    [InlineData("DOCX")]
    [InlineData("CSV")]
    [InlineData("SVG")]
    [InlineData("PNG")]
    public async Task RevokedDuringLayoutCannotPublishLateOutput(string format)
    {
        HookMeasurer measurer = new();
        var state = await CreateAsync(measurer);
        Assert.True(await state.ApplyPreviewDataAsync(Data));
        var text = Assert.IsType<TextObject>(state.Report.Pages[0].Bands[0].Components[0]);
        text.AutoWidth = true;
        measurer.Action = state.RevokePreviewData;
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.True(measurer.Called);
        Assert.Equal(string.Empty, result);
        Assert.Null(state.PreviewHtml);
        Assert.Null(state.PdfDataUrl);
        Assert.Null(state.XlsxDataUrl);
        Assert.Null(state.DocxDataUrl);
        Assert.Null(state.CsvDataUrl);
        Assert.Null(state.SvgDataUrl);
        Assert.Null(state.PngDataUrl);
        Assert.NotNull(state.ErrorMessage);
    }

    private sealed class HookMeasurer : IReportTextMeasurer
    {
        internal Action? Action { get; set; }
        internal bool Called { get; private set; }
        public double MeasureWidth(string text, LayoutComponent style)
        {
            if (!Called) { Called = true; Action?.Invoke(); }
            return text.Length;
        }
    }
}
