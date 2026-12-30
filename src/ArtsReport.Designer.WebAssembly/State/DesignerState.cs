using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Data;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Scripting.DisplayRules;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 表示 WebAssembly 设计器运行状态。
/// </summary>
public sealed partial class DesignerState
{
    // 原始 FRX 只在当前编辑会话和它的撤销节点间共享，不进入 JSON、临时数据或另一份模板。
    private FrxReportTemplateSerializer.EditSource? _frxSource;
    // 设计器必须直接注册 FRX 序列化器；否则扩展名虽能识别，最终仍会被普通 XML 读取器误判。
    private readonly ReportTemplateService _templateService = FastReportTemplateServiceFactory.CreateForDesigner();
    private readonly ReportDataService _dataService = new();
    private readonly ReportLayoutEngine _layoutEngine = new();
    private readonly IReportTextMeasurer? _textMeasurer;
    private readonly HtmlReportRenderer _htmlRenderer = new();
    private readonly IReportRenderer _pdfExporter = new PdfReportExporter();
    private readonly XlsxReportExporter _xlsxExporter = new();
    private readonly DocxReportExporter _docxExporter = new();
    private readonly CsvReportExporter _csvExporter = new();
    private readonly SvgReportExporter _svgExporter = new();
    private readonly IReportRenderer _pngExporter = new PngReportExporter();
    private readonly BasicReportExpressionEvaluator _expressionEvaluator = new();
    private readonly ReportTemplateValidator _templateValidator = new();
    private readonly List<DesignerEditSnapshot> _undoSnapshots = [];
    private readonly List<DesignerEditSnapshot> _redoSnapshots = [];
    private readonly List<ReportComponent> _selectedComponents = [];
    private ReportDataSource? _dragDataSource;
    private ReportDataField? _dragDataField;
    private DesignerToolKind? _dragTool;

    /// <summary>
    /// 初始化 <see cref="DesignerState"/> 类的新实例。
    /// </summary>
    public DesignerState() : this(null) { }

    /// <summary>插入可拖动的 PDF 签名区域，实际证书由阅读器选择。</summary>
    internal void AddDigitalSignature() => AddComponent(new DigitalSignatureObject
    {
        Name = CreateComponentName("Signature"), Left = 5, Top = 1, Width = 50, Height = 15,
    });

    /// <summary>使用宿主提供的真实字体策略创建状态；空值保留既有无平台测量行为。</summary>
    /// <param name="textMeasurer">浏览器或其他宿主的本次布局测量策略，不保存到模板。</param>
    public DesignerState(IReportTextMeasurer? textMeasurer)
    {
        _textMeasurer = textMeasurer;
        Report = CreateDefaultReport();
        _savedReportJson = null;
        SelectedPage = Report.Pages[0];
        SelectedBand = SelectedPage.Bands[0];
        Viewport.Changed += NotifyChanged;
    }

    /// <summary>
    /// 当设计器状态发生变化时触发。
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// 获取当前报表文档。
    /// </summary>
    /// <summary>
    /// 获取设计器统一视口状态，用于画布、标尺和交互坐标换算。
    /// </summary>
    public DesignerViewportState Viewport { get; } = new();

    /// <summary>
    /// 获取当前报表文档。
    /// </summary>
    public ReportDocument Report { get; private set; }

    /// <summary>
    /// 获取当前选中页面。
    /// </summary>
    public ReportPage? SelectedPage { get; private set; }

    /// <summary>
    /// 获取当前选中报表带。
    /// </summary>
    public ReportBand? SelectedBand { get; private set; }

    /// <summary>
    /// 获取当前选中组件。
    /// </summary>
    public ReportComponent? SelectedComponent { get; private set; }

    /// <summary>
    /// 获取当前画布选中的组件集合。集合中的最后一项是属性面板正在编辑的主选组件。
    /// </summary>
    public IReadOnlyList<ReportComponent> SelectedComponents => _selectedComponents;

    /// <summary>
    /// 获取或设置画布是否按网格吸附。吸附只作用于鼠标拖动和缩放，不改变属性面板输入的精确数值。
    /// </summary>
    public bool IsGridSnapEnabled { get; set; } = true;

    /// <summary>
    /// 获取画布网格间距，单位为毫米。
    /// </summary>
    public double GridSize => 2.5;

    /// <summary>
    /// 获取当前模板是否有未保存修改。
    /// </summary>
    public bool HasUnsavedChanges { get; private set; }

    /// <summary>
    /// 获取最近一次设计器错误消息。
    /// </summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>
    /// 获取最近一次操作消息。
    /// </summary>
    public string? StatusMessage { get; private set; }

    /// <summary>
    /// 获取是否正在执行设计器操作。
    /// </summary>
    public bool IsBusy { get; private set; }

    /// <summary>
    /// 获取是否可以撤销。
    /// </summary>
    public bool CanUndo => _undoSnapshots.Count > 0;

    /// <summary>
    /// 获取是否可以重做。
    /// </summary>
    public bool CanRedo => _redoSnapshots.Count > 0;

    /// <summary>
    /// 获取最近一次 HTML 预览内容。
    /// </summary>
    public string? PreviewHtml { get; private set; }

    /// <summary>
    /// 获取最近一次 PDF 数据地址。
    /// </summary>
    public string? PdfDataUrl { get; private set; }

    /// <summary>获取最近生成的 XLSX 数据地址。</summary>
    public string? XlsxDataUrl { get; private set; }

    /// <summary>获取最近生成的 DOCX 数据地址。</summary>
    public string? DocxDataUrl { get; private set; }

    /// <summary>获取最近生成的 CSV 数据地址。</summary>
    public string? CsvDataUrl { get; private set; }

    /// <summary>获取最近生成的 SVG 数据地址。</summary>
    public string? SvgDataUrl { get; private set; }

    /// <summary>获取最近生成的 PNG 数据地址。</summary>
    public string? PngDataUrl { get; private set; }

    /// <summary>获取最近一次模板校验发现的问题。</summary>
    public IReadOnlyList<ReportValidationIssue> ValidationIssues { get; private set; } = [];

    /// <summary>当前文档导入时发现的兼容性损失；独立于模型校验，普通编辑不会清除。</summary>
    public IReadOnlyList<ReportImportDiagnostic> ImportDiagnostics { get; private set; } = [];

    /// <summary>立即校验当前模板，并更新设计器消息和问题列表。</summary>
    public void ValidateReport()
    {
        ValidationIssues = _templateValidator.Validate(Report, _openedFrx || _hostPageNumbers is not null).Concat(ValidateExpressionReferences()).ToArray();
        int errors = ValidationIssues.Count(issue => issue.Severity == ReportValidationSeverity.Error);
        int warnings = ValidationIssues.Count(issue => issue.Severity == ReportValidationSeverity.Warning);
        StatusMessage = ValidationIssues.Count == 0 ? "模板校验通过。" : $"模板校验完成：{errors} 个错误，{warnings} 个警告。";
        ErrorMessage = null;
        NotifyChanged();
    }

    /// <summary>判断指定组件是否出现在最近一次模板校验的问题列表中。</summary>
    /// <param name="component">待检查的组件。</param>
    /// <returns>至少存在一个可定位到该组件的问题时返回 <see langword="true"/>。</returns>
    public bool HasValidationIssue(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return ValidationIssues.Any(issue => string.Equals(issue.ObjectId, component.Id, StringComparison.Ordinal));
    }

    /// <summary>只定位当前校验产生的问题，按稳定标识切换页面、报表带、组件或单元格。</summary>
    /// <param name="issue">需要定位的问题。</param>
    public void SelectValidationIssue(ReportValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (string.IsNullOrWhiteSpace(issue.ObjectId) || !ValidationIssues.Any(current => ReferenceEquals(current, issue))) return;
        string guidance = DesignerValidationHelp.For(issue);
        if (_bandExpressionIssueTargets.TryGetValue(issue, out ReportBand? targetBand))
        {
            if (!Report.Pages.Any(page => page.Bands.Contains(targetBand))) return;
            StatusMessage = $"已定位数据带表达式问题：{issue.Path}。{guidance}";
            SelectBand(targetBand);
            return;
        }
        foreach (ReportPage page in Report.Pages)
        {
            if (page.Id == issue.ObjectId)
            {
                StatusMessage = $"已定位页面 {page.Name}（{issue.Code}）。{guidance}";
                SelectPage(page);
                return;
            }
            foreach (ReportBand band in page.Bands)
            {
                if (band.Id == issue.ObjectId)
                {
                    StatusMessage = $"已定位报表带 {band.Name}（{issue.Code}）。{guidance}";
                    SelectBand(band);
                    return;
                }
                ReportComponent? component = EnumerateComponents(band.Components)
                    .FirstOrDefault(item => string.Equals(item.Id, issue.ObjectId, StringComparison.Ordinal));
                if (component is null) continue;
                if (_expressionIssueTargets.TryGetValue(issue, out var target))
                {
                    if (!ReferenceEquals(component, target.Component)) return;
                    if (component is TableObject table && target.Cell is not null)
                    {
                        if (!table.Rows.Any(row => row.Cells.Any(cell => ReferenceEquals(cell, target.Cell)))) return;
                        StatusMessage = $"已定位单元格表达式问题：{issue.Code}。{guidance}";
                        SelectTableCell(table, target.Cell);
                        return;
                    }
                }
                StatusMessage = $"已定位模板问题：{issue.Code}。{guidance}";
                SelectComponent(component);
                return;
            }
        }
    }
    /// <summary>
    /// 新建默认报表。
    /// </summary>
    public void NewReport() => BeginNewReport(CreateDefaultReport());

    /// <summary>从统一空白工厂开始设计，不继承示例数据、预览快照、对话框或已有模板的扩展节点。</summary>
    internal void NewBlankReport() => BeginNewReport(ReportDocumentFactory.CreateBlank());

    /// <summary>用全新报表替换当前草稿，并将整次替换作为一个可撤销操作。</summary>
    /// <param name="document">已经构造好的初始页及空白报表带。</param>
    private void BeginNewReport(ReportDocument document)
    {
        CaptureUndoSnapshot();
        _savedReportJson = null;
        Report = document;
        _openedFrx = false;
        _frxSource = null;
        InvalidateScriptAnalysis();
        InvalidateValidationIssues(documentChanged: true);
        ResetPreviewData(false, true);
        ImportDiagnostics = [];
        SelectedPage = Report.Pages[0];
        SelectedBand = SelectedPage.Bands[0];
        SelectedComponent = null;
        ResetComponentSelection();
        StatusMessage = "已新建报表。";
        ErrorMessage = null;
        HasUnsavedChanges = true;
        _redoSnapshots.Clear();
        NotifyChanged();
    }

    /// <summary>
    /// 从 JSON 模板内容打开报表。
    /// </summary>
    /// <param name="templateJson">模板 JSON 内容。</param>
    /// <returns>异步任务。</returns>
    public async Task OpenJsonAsync(string templateJson)
    {
        await OpenTemplateAsync(templateJson, "report.artsreport.json").ConfigureAwait(false);
    }

    /// <summary>
    /// 根据模板文件名从模板内容打开报表，支持 JSON、XML 和 FastReport FRX。
    /// </summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="fileName">模板文件名，用于识别模板格式。</param>
    /// <returns>异步任务。</returns>
    public Task OpenTemplateAsync(string templateContent, string fileName) => OpenTemplateAsync(templateContent, fileName, false);

    /// <summary>按本次FRX导入策略打开模板；恢复缺省单格留白可能改变布局，旧入口保留旧几何。</summary>
    /// <param name="templateContent">模板内容。</param>
    /// <param name="fileName">用于格式识别的模板文件名。</param>
    /// <param name="restoreNativeCellPadding">是否恢复原生缺省单格留白；JSON/XML忽略。</param>
    /// <returns>异步任务，失败保留既有报表并记录错误。</returns>
    public Task OpenTemplateAsync(string templateContent, string fileName, bool restoreNativeCellPadding) => OpenTemplateCoreAsync(templateContent, fileName, restoreNativeCellPadding, null);

    /// <summary>原子打开宿主模板及显式数据：两者均预检成功才替换当前文档，不通过跨消息获取新scope配旧数据。</summary>
    /// <param name="templateContent">模板正文。</param>
    /// <param name="fileName">格式提示文件名。</param>
    /// <param name="previewData">版本1临时JSON信封，不写入模板。</param>
    public Task OpenTemplateWithPreviewDataAsync(string templateContent, string fileName, string previewData)
    {
        ArgumentNullException.ThrowIfNull(previewData);
        return OpenTemplateCoreAsync(templateContent, fileName, false, previewData);
    }

    private async Task OpenTemplateCoreAsync(string templateContent, string fileName, bool restoreNativeCellPadding, string? previewData)
    {
        if (string.IsNullOrWhiteSpace(templateContent))
        {
            SetError("模板内容不能为空。");
            return;
        }

        string effectiveFileName = NormalizeTemplateFileName(fileName);
        ReportDocument previous = Report;
        int version = _previewDataVersion;

        try
        {
            IsBusy = true;
            NotifyChanged();
            await using MemoryStream stream = new(Encoding.UTF8.GetBytes(templateContent));
            ReportLoadOptions options = new() { RestoreNativeCellPadding = restoreNativeCellPadding };
            ReportDocument report = await _templateService.LoadAsync(stream, effectiveFileName, options).ConfigureAwait(false);
            ReportPreviewData? data = previewData is null ? null : ReportPreviewData.Parse(report, previewData);
            if (data is not null) await data.ResolveAsync(report).ConfigureAwait(false);
            byte[] savePoint = ReportTemplateService.CaptureSnapshot(report);
            var source = options.LoadedFormat == TemplateFormat.Frx
                ? FrxReportTemplateSerializer.EditSource.Capture(templateContent, report, options.Diagnostics.Count > 0,
                    EnumerateComponents(report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components))) : null;
            EnsurePreviewDataVersion(version);
            if (!ReferenceEquals(previous, Report)) throw new ReportDataSourceException("打开期间报告已改变，未发布旧请求。");
            CaptureUndoSnapshot();
            _openedFrx = effectiveFileName.EndsWith(".frx", StringComparison.OrdinalIgnoreCase);
            _frxSource = source;
            LoadReport(report, options.Diagnostics.Count == 0 ? "已打开模板。" : $"已打开模板，但有 {options.Diagnostics.Count} 项兼容性警告；请保留原始文件并检查导入诊断。", savePoint, data);
            ImportDiagnostics = options.Diagnostics.ToArray();
        }
        catch (Exception exception) when (exception is ReportTemplateSerializationException or ReportDataSourceException)
        {
            SetError($"打开模板失败：{exception.Message}");
        }
        finally
        {
            IsBusy = false;
            NotifyChanged();
        }
    }

    /// <summary>
    /// 将当前报表保存为 JSON 模板内容。
    /// </summary>
    /// <returns>JSON 模板内容。</returns>
    public async Task<string> SaveJsonAsync()
    {
        return await SaveTemplateAsync("report.artsreport.json").ConfigureAwait(false);
    }

    /// <summary>
    /// 根据模板文件名生成模板内容，支持 JSON、XML 和 FastReport FRX。
    /// </summary>
    /// <param name="fileName">模板文件名，用于识别模板格式。</param>
    /// <returns>模板内容。</returns>
    public async Task<string> SaveTemplateAsync(string fileName)
    {
        await using MemoryStream stream = new();

        try
        {
            IsBusy = true;
            NotifyChanged();
            var source = _frxSource;
            var owner = Report;
            await _templateService.SaveAsync(stream, NormalizeTemplateFileName(fileName), owner).ConfigureAwait(false);
            string template = Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
            if (source is not null && NormalizeTemplateFileName(fileName).EndsWith(".frx", StringComparison.OrdinalIgnoreCase))
                template = source.Merge(template, EnumerateComponents(owner.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)));

            // 这里只生成内存文本，既没有写入文件，也无法证明用户已保留下载，不能清除未保存标记。
            ErrorMessage = null;
            StatusMessage = "已生成模板。";
            return template;
        }
        catch (ReportTemplateSerializationException exception)
        {
            SetError($"生成模板失败：{exception.Message}");
            return string.Empty;
        }
        finally
        {
            IsBusy = false;
            NotifyChanged();
        }
    }

    private static string NormalizeTemplateFileName(string fileName)
    {
        return string.IsNullOrWhiteSpace(fileName) ? "report.artsreport.json" : fileName.Trim();
    }

    /// <summary>
    /// 生成当前报表的 HTML 预览。
    /// </summary>
    /// <returns>HTML 预览内容。</returns>
    public Task<string> PreviewHtmlAsync() => PreviewHtmlWithInputsAsync(null);

    /// <summary>用本次表单输入生成设计预览。仅向本次布局上下文写入已声明控件的值。</summary>
    /// <param name="inputs">按成员完整路径提供的输入，为空时使用模板中的声明值。</param>
    /// <returns>预览 HTML，失败时沿用统一的错误提示并返回空串。</returns>
    internal async Task<string> PreviewHtmlWithInputsAsync(IReadOnlyDictionary<string, string>? inputs)
    {
        EndInteractivePreview();
        return await RenderPreviewAsync(inputs, false).ConfigureAwait(false);
    }

    /// <summary>根据本次表单值和当前展开状态渲染。交互刷新期间保留原框架，避免丢失滚动位置。</summary>
    /// <param name="inputs">仅本轮生效的声明式表单值。</param>
    /// <param name="refresh">是否由当前预览中的有效操作发起。</param>
    /// <returns>最新预览或失败时的空串。</returns>
    private async Task<string> RenderPreviewAsync(IReadOnlyDictionary<string, string>? inputs, bool refresh)
    {
        try
        {
            int previewVersion = _previewDataVersion;
            int generation = _interactivePreviewGeneration;
            // 新尝试不复用旧快照；字体准备/数据/布局失败时也不能继续展示上次结果。
            if (!refresh) PreviewHtml = null;
            // 普通预览重试不改变导出参数，保留其他格式的有效结果。
            if (refresh || inputs is { Count: > 0 }) ClearGeneratedDownloads();
            IsLayoutOnlyPreview = false;
            IsBusy = true;
            NotifyChanged();
            bool layoutOnly = CanPreviewFrxLayout();
            RenderContext context = await CreateRenderContextAsync(RenderFormat.Html, layoutOnly, inputs).ConfigureAwait(false);
            if (generation != _interactivePreviewGeneration) return string.Empty;
            context.Purpose = Layout.Output.RenderPurpose.Preview;
            var commands = new Dictionary<string, (string Name, string Key)>(StringComparer.Ordinal);
            _matrixDetailCommands.Clear();
            _chartDetailCommands.Clear();
            if (!layoutOnly) context.FormatOptions = CreateDetailInteraction(commands);
            RenderResult result = await _htmlRenderer.RenderAsync(context).ConfigureAwait(false);
            EnsurePreviewDataVersion(previewVersion);
            if (generation != _interactivePreviewGeneration)
            {
                _matrixDetailCommands.Clear();
                return string.Empty;
            }
            _detailCommands = commands;
            _currentPreviewInputs = inputs is null ? null : new Dictionary<string, string>(inputs, StringComparer.Ordinal);
            PreviewHtml = Encoding.UTF8.GetString(result.Content);
            IsLayoutOnlyPreview = layoutOnly;
            ErrorMessage = null;
            StatusMessage = layoutOnly ? "已生成版式预览。未载入业务数据，明细带显示一行空白。" : "已生成 HTML 预览。";
            NotifyChanged();
            return PreviewHtml;
        }
        catch (Exception exception) when (exception is ReportDataSourceException or ReportLayoutException or ReportRenderingException or ReportExpressionException)
        {
            EndInteractivePreview();
            SetError($"生成预览失败：{exception.Message}");
            return string.Empty;
        }
        finally
        {
            IsBusy = false;
            NotifyChanged();
        }
    }

    /// <summary>
    /// 生成当前报表的 PDF 数据地址。
    /// </summary>
    /// <returns>PDF 数据地址。</returns>
    public async Task<string> ExportPdfDataUrlAsync()
    {
        try
        {
            int previewVersion = _previewDataVersion;
            PdfDataUrl = null;
            IsBusy = true;
            NotifyChanged();
            RenderContext context = await CreateRenderContextAsync(RenderFormat.Pdf).ConfigureAwait(false);
            RenderResult result = await _pdfExporter.RenderAsync(context).ConfigureAwait(false);
            EnsurePreviewDataVersion(previewVersion);
            PdfDataUrl = $"data:{result.ContentType};base64,{Convert.ToBase64String(result.Content)}";
            ErrorMessage = null;
            StatusMessage = _browserRuntime is null ? "已生成 PDF。" : "已生成 PDF。浏览器按页绘制图像，签名域可在阅读器中签署。";
            NotifyChanged();
            return PdfDataUrl;
        }
        catch (Exception exception) when (exception is ReportDataSourceException or ReportLayoutException or ReportRenderingException or ReportExpressionException)
        {
            SetError($"生成 PDF 失败：{exception.Message}");
            return string.Empty;
        }
        finally
        {
            IsBusy = false;
            NotifyChanged();
        }
    }

    /// <summary>
    /// 生成当前报表的 XLSX 数据地址。
    /// </summary>
    /// <returns>XLSX 数据地址。</returns>
    public Task<string> ExportXlsxDataUrlAsync() => ExportXlsxDataUrlAsync(false);

    /// <summary>按单次打印缩放策略生成 XLSX，不修改模板也不启用单元格公式。</summary>
    /// <param name="fitToPage">是否将每个布局页面缩放到一张纸；false保留100%尺寸。</param>
    /// <returns>可下载的XLSX数据地址。</returns>
    public Task<string> ExportXlsxDataUrlAsync(bool fitToPage) => ExportXlsxDataUrlAsync(fitToPage, false);

    /// <summary>按本次缩放及留白快照策略导出；不修改模板，不启用公式。快照图层不随底层数值编辑而自动刷新。</summary>
    /// <param name="fitToPage">是否按一页打印缩放。</param>
    /// <param name="cellPaddingOverlay">是否显式选择留白快照叠加。</param>
    /// <returns>可下载的XLSX数据地址；失败时返回空并记录中文错误。</returns>
    public Task<string> ExportXlsxDataUrlAsync(bool fitToPage, bool cellPaddingOverlay) => ExportXlsxDataUrlAsync(fitToPage, cellPaddingOverlay, false);

    /// <summary>按显式富文本框策略导出RTF；对应文字进入可编辑Drawing而非原生单元格，不修改模板或启用公式。</summary>
    /// <param name="fitToPage">是否按一页打印缩放。</param>
    /// <param name="cellPaddingOverlay">是否叠加表格留白快照。</param>
    /// <param name="richTextAsDrawing">是否将RTF转换为可编辑富文本框。</param>
    /// <returns>数据地址；失败返回空并保留编辑。</returns>
    public Task<string> ExportXlsxDataUrlAsync(bool fitToPage, bool cellPaddingOverlay, bool richTextAsDrawing)
        => ExportXlsxDataUrlAsync(fitToPage, cellPaddingOverlay, richTextAsDrawing, null, null);

    /// <summary>功能区显式指定冻结窗格。空值沿用工作簿默认策略，零关闭该轴冻结。</summary>
    internal async Task<string> ExportXlsxDataUrlAsync(bool fitToPage, bool cellPaddingOverlay, bool richTextAsDrawing,
        int? frozenRows, int? frozenColumns, IReadOnlyDictionary<int, XlsxFreezePaneOptions>? worksheetPanes = null)
    {
        try
        {
            int previewVersion = _previewDataVersion;
            // 先失效再发布忙碌事件，失败或异步准备期间均不能下载上次策略生成的文件。
            XlsxDataUrl = null;
            IsBusy = true;
            NotifyChanged();
            if (frozenRows is < 0 or > 1048575 || frozenColumns is < 0 or > 16383)
            {
                SetError("请在表格设置中输入有效的冻结行数（0 至 1048575）和列数（0 至 16383）。");
                return string.Empty;
            }
            RenderContext context = await CreateRenderContextAsync(RenderFormat.Xlsx).ConfigureAwait(false);
            context.FormatOptions = new XlsxExportOptions { FitToPage = fitToPage, RichTextAsDrawing = richTextAsDrawing,
                FrozenRowCount = frozenRows, FrozenColumnCount = frozenColumns, WorksheetFreezePanes = worksheetPanes,
                CellPaddingMode = cellPaddingOverlay ? XlsxCellPaddingMode.DrawingOverlay : XlsxCellPaddingMode.Reject };
            RenderResult result = await _xlsxExporter.RenderAsync(context).ConfigureAwait(false);
            EnsurePreviewDataVersion(previewVersion);
            XlsxDataUrl = $"data:{result.ContentType};base64,{Convert.ToBase64String(result.Content)}";
            ErrorMessage = null;
            StatusMessage = cellPaddingOverlay ? "已生成 XLSX（留白文本为快照，修改原值不会自动刷新显示）。" : "已生成 XLSX。";
            if (richTextAsDrawing) StatusMessage += "RTF已使用可编辑富文本框，不产生对应原生单元格值。";
            NotifyChanged();
            return XlsxDataUrl;
        }
        catch (ArgumentOutOfRangeException exception) when (IsFreezeOptionError(exception))
        {
            SetError(FreezeErrorMessage(exception));
            return string.Empty;
        }
        catch (Exception exception) when (exception is ReportDataSourceException or ReportLayoutException or ReportRenderingException or ReportExpressionException)
        {
            SetError($"生成 XLSX 失败：{exception.Message}");
            return string.Empty;
        }
        finally
        {
            IsBusy = false;
            NotifyChanged();
        }
    }
    /// <summary>生成当前报表的 DOCX 数据地址。</summary>
    public async Task<string> ExportDocxDataUrlAsync() => await ExportAdditionalFormatAsync(_docxExporter, RenderFormat.Docx, "DOCX", value => DocxDataUrl = value).ConfigureAwait(false);

    /// <summary>生成当前报表的 CSV 数据地址。</summary>
    public async Task<string> ExportCsvDataUrlAsync() => await ExportAdditionalFormatAsync(_csvExporter, RenderFormat.Csv, "CSV", value => CsvDataUrl = value).ConfigureAwait(false);

    /// <summary>生成当前报表的 SVG 数据地址。</summary>
    public async Task<string> ExportSvgDataUrlAsync() => await ExportAdditionalFormatAsync(_svgExporter, RenderFormat.Svg, "SVG", value => SvgDataUrl = value).ConfigureAwait(false);

    /// <summary>生成当前报表的 PNG 数据地址。</summary>
    public async Task<string> ExportPngDataUrlAsync() => await ExportAdditionalFormatAsync(_pngExporter, RenderFormat.Png, "PNG", value => PngDataUrl = value).ConfigureAwait(false);

    /// <summary>当前报表的 ODS 下载地址。</summary>
    internal string? OdsDataUrl { get; private set; }

    /// <summary>使用当前预览数据生成 ODS，失败时清除上次的下载地址。</summary>
    internal Task<string> ExportOdsDataUrlAsync(OdsExportOptions options) =>
        ExportAdditionalFormatAsync(new OdsReportExporter(), RenderFormat.Ods, "ODS", value => OdsDataUrl = value, options);

    /// <summary>当前报表的 ODT 下载地址。</summary>
    internal string? OdtDataUrl { get; private set; }

    /// <summary>使用当前预览数据生成 ODT，失败时清除上次的下载地址。</summary>
    internal Task<string> ExportOdtDataUrlAsync() =>
        ExportAdditionalFormatAsync(new OdtReportExporter(), RenderFormat.Odt, "ODT", value => OdtDataUrl = value);

    /// <summary>当前报表的 RTF 下载地址。</summary>
    internal string? RtfDataUrl { get; private set; }

    /// <summary>使用当前预览数据生成 RTF，失败时清除上次的下载地址。</summary>
    internal Task<string> ExportRtfDataUrlAsync() =>
        ExportAdditionalFormatAsync(new RtfReportExporter(), RenderFormat.Rtf, "RTF", value => RtfDataUrl = value);

    /// <summary>当前报表的 XML 下载地址。</summary>
    internal string? XmlDataUrl { get; private set; }

    /// <summary>使用当前预览数据生成 XML，失败时清除上次的下载地址。</summary>
    internal Task<string> ExportXmlDataUrlAsync() =>
        ExportAdditionalFormatAsync(new XmlReportExporter(), RenderFormat.Xml, "XML", value => XmlDataUrl = value);

    /// <summary>只转换工作表设置的输入错误，其他参数异常仍由原流程处理。</summary>
    private static bool IsFreezeOptionError(ArgumentOutOfRangeException error) =>
        error.ParamName is "FrozenRowCount" or "FrozenColumnCount" or "WorksheetFreezePanes" ||
        error.ParamName?.StartsWith("WorksheetFreezePanes[", StringComparison.Ordinal) == true;

    private static string FreezeErrorMessage(ArgumentOutOfRangeException error) =>
        error.ParamName == "WorksheetFreezePanes"
            ? $"导出结果中没有第 {error.ActualValue} 张工作表，请在表格设置中移除对应规则。"
            : "请检查表格设置中的冻结行数（0 至 1048575）和列数（0 至 16383）。";

    private async Task<string> ExportAdditionalFormatAsync(IReportRenderer renderer, RenderFormat format, string displayName, Action<string> assign, object? options = null)
    {
        try
        {
            int previewVersion = _previewDataVersion;
            assign(string.Empty);
            IsBusy = true; NotifyChanged();
            RenderContext context = await CreateRenderContextAsync(format).ConfigureAwait(false);
            if (options is not null) context.FormatOptions = options;
            RenderResult result = await renderer.RenderAsync(context).ConfigureAwait(false);
            EnsurePreviewDataVersion(previewVersion);
            string value = $"data:{result.ContentType};base64,{Convert.ToBase64String(result.Content)}";
            assign(value); ErrorMessage = null; StatusMessage = $"已生成 {displayName}。"; NotifyChanged(); return value;
        }
        catch (ArgumentOutOfRangeException exception) when (format == RenderFormat.Ods && IsFreezeOptionError(exception))
        {
            SetError(FreezeErrorMessage(exception));
            return string.Empty;
        }
        catch (Exception exception) when (exception is ReportDataSourceException or ReportLayoutException or ReportRenderingException or ReportExpressionException)
        {
            SetError($"生成 {displayName} 失败：{exception.Message}"); return string.Empty;
        }
        finally { IsBusy = false; NotifyChanged(); }
    }
    /// <summary>
    /// 选择报表根节点，用于编辑报表级属性和数据源。
    /// </summary>
    public void SelectReport()
    {
        SelectedPage = null;
        SelectedBand = null;
        SelectedComponent = null;
        ResetComponentSelection();
        NotifyChanged();
    }

    /// <summary>
    /// 选择指定报表页面。
    /// </summary>
    /// <param name="page">报表页面。</param>
    public void SelectPage(ReportPage page)
    {
        IsScriptEditorOpen = false;
        SelectedPage = page;
        SelectedBand = null;
        SelectedComponent = null;
        ResetComponentSelection();
        NotifyChanged();
    }

    /// <summary>
    /// 选择指定报表带。
    /// </summary>
    /// <param name="band">报表带。</param>
    public void SelectBand(ReportBand band)
    {
        SelectedPage = Report.Pages.FirstOrDefault(page => page.Bands.Contains(band)) ?? SelectedPage;
        SelectedBand = band;
        SelectedComponent = null;
        ResetComponentSelection();
        NotifyChanged();
    }

    /// <summary>
    /// 选择指定报表组件。
    /// </summary>
    /// <param name="component">报表组件。</param>
    public void SelectComponent(ReportComponent component)
    {
        SelectComponent(component, false);
    }

    /// <summary>选择组件，并可保留已有选择形成多选。</summary>
    public void SelectComponent(ReportComponent component, bool extendSelection)
    {
        UpdateComponentSelection(component, extendSelection);
        NotifyChanged();
    }

    /// <summary>
    /// 将多选集合中的指定组件提升为主选择对象，同时保留其他已选组件。
    /// 主对象用于属性面板、缩放手柄、对齐和等尺寸命令；未选中的组件不会被隐式加入集合。
    /// </summary>
    /// <param name="component">需要提升的已选组件。</param>
    public void SetPrimarySelectedComponent(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (!_selectedComponents.Remove(component)) return;

        // 主对象始终放在选择集合末尾，保持 SelectedComponents 现有公开约定。
        _selectedComponents.Add(component);
        SelectedComponent = component;
        NotifyChanged();
    }

    /// <summary>
    /// 更新报表名称。
    /// </summary>
    /// <param name="name">报表名称。</param>
    public void UpdateReportName(string name)
    {
        CaptureEditSnapshot();
        Report.Name = name;
        MarkChanged();
    }

    /// <summary>添加一个数据连接定义；优先选用集成系统提供的首个驱动，连接只作为模板元数据保存。</summary>
    public void AddDataConnection() => AddDataConnection(null);

    /// <summary>使用指定提供程序名称添加一个数据连接定义；连接只作为模板元数据保存，不会由设计器主动打开。</summary>
    /// <param name="providerName">目标提供程序名称；为空时优先选用宿主注册的首个驱动。</param>
    public void AddDataConnection(string? providerName)
    {
        CaptureEditSnapshot();
        int index = Report.DataConnections.Count + 1;
        string effectiveProvider = !string.IsNullOrWhiteSpace(providerName)
            ? providerName.Trim()
            : HostDatabaseProviders.FirstOrDefault()?.ProviderName ?? "MsSqlDataConnection";
        Report.DataConnections.Add(new ReportDataConnection { Name = $"Connection{index}", Provider = effectiveProvider });
        MarkChanged();
    }

    /// <summary>更新数据连接定义并进入撤销栈。</summary>
    public void UpdateDataConnection(ReportDataConnection connection, Action<ReportDataConnection> update)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(update);
        CaptureEditSnapshot();
        update(connection);
        MarkChanged();
    }

    /// <summary>删除数据连接，并清除数据源中指向该连接的引用。</summary>
    public void RemoveDataConnection(ReportDataConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        CaptureEditSnapshot();
        Report.DataConnections.Remove(connection);
        foreach (ReportDataSource source in Report.DataSources.Where(source => string.Equals(source.ConnectionName, connection.Name, StringComparison.OrdinalIgnoreCase))) source.ConnectionName = null;
        MarkChanged();
    }
    /// <summary>添加数据源关系定义。</summary>
    public void AddDataRelation()
    {
        CaptureEditSnapshot();
        int index = Report.DataRelations.Count + 1;
        Report.DataRelations.Add(new ReportDataRelation { Name = $"Relation{index}" });
        MarkChanged();
    }

    /// <summary>更新数据源关系定义并进入撤销栈。</summary>
    public void UpdateDataRelation(ReportDataRelation relation, Action<ReportDataRelation> update)
    {
        ArgumentNullException.ThrowIfNull(relation); ArgumentNullException.ThrowIfNull(update);
        CaptureEditSnapshot();
        update(relation);
        ClearOrphanedDialogLinks();
        MarkChanged();
    }

    /// <summary>删除数据源关系定义。</summary>
    public void RemoveDataRelation(ReportDataRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);
        CaptureEditSnapshot();
        Report.DataRelations.Remove(relation);
        ClearOrphanedDialogLinks();
        MarkChanged();
    }

    /// <summary>向指定数据源添加查询参数。</summary>
    public void AddDataParameter(ReportDataSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int index = 1;
        while (source.Parameters.Any(parameter => string.Equals(parameter.Name, $"Parameter{index}", StringComparison.OrdinalIgnoreCase))) index++;
        CaptureEditSnapshot();
        source.Parameters.Add(new ReportDataParameter { Name = $"Parameter{index}" });
        MarkChanged();
    }

    /// <summary>先在副本上更新并校验查询参数，成功后一次提交撤销事务；失败保留原参数。</summary>
    /// <param name="parameter">待编辑的查询参数。</param>
    /// <param name="update">对参数副本执行的修改，不能依赖副本对象标识。</param>
    /// <exception cref="ArgumentOutOfRangeException">长度低于-1或方向不是有效参数方向。</exception>
    public void UpdateDataParameter(ReportDataParameter parameter, Action<ReportDataParameter> update)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        ArgumentNullException.ThrowIfNull(update);
        ReportDataParameter candidate = new();
        CopyDataParameter(parameter, candidate);
        update(candidate);
        if (candidate.Size < -1)
            throw new ArgumentOutOfRangeException(nameof(parameter), "参数长度不能小于-1。");
        if (!Enum.IsDefined(candidate.Direction))
            throw new ArgumentOutOfRangeException(nameof(parameter), "参数方向无效。");
        CaptureEditSnapshot();
        CopyDataParameter(candidate, parameter);
        MarkChanged();
    }

    /// <summary>在参数草稿和模型间复制完整定义，保留空默认值、显式零精度及Provider元数据。</summary>
    private static void CopyDataParameter(ReportDataParameter source, ReportDataParameter target)
    {
        target.Name = source.Name;
        target.DataType = source.DataType;
        target.Expression = source.Expression;
        target.DefaultValue = source.DefaultValue;
        target.Size = source.Size;
        target.Precision = source.Precision;
        target.Scale = source.Scale;
        target.Direction = source.Direction;
    }

    /// <summary>删除指定查询参数。</summary>
    public void RemoveDataParameter(ReportDataSource source, ReportDataParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(parameter); CaptureEditSnapshot(); source.Parameters.Remove(parameter); MarkChanged();
    }
    /// <summary>
    /// 添加 JSON 数据源定义。
    /// </summary>
    public void AddDataSource()
    {
        CaptureEditSnapshot();
        int index = Report.DataSources.Count + 1;
        Report.DataSources.Add(new ReportDataSource
        {
            Name = $"Data{index}",
            Kind = ReportDataSourceKind.Json,
            Source = "[]",
        });
        MarkChanged();
    }

    /// <summary>
    /// 删除数据源定义。至少保留一个数据源，避免默认预览失效。
    /// </summary>
    /// <param name="dataSource">数据源定义。</param>
    public void RemoveDataSource(ReportDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        if (Report.DataSources.Count <= 1)
        {
            return;
        }

        CaptureEditSnapshot();
        Report.DataSources.Remove(dataSource);
        foreach (ReportBand band in Report.Pages.SelectMany(page => page.Bands))
        {
            if (string.Equals(band.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase)) band.DataSourceName = null;
            foreach (ReportComponent component in EnumerateComponents(band.Components))
            {
                if (component is ChartObject chart)
                {
                    if (string.Equals(chart.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase)) chart.DataSourceName = null;
                    foreach (ChartSeriesDefinition series in chart.Series.Where(series => string.Equals(series.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase))) series.DataSourceName = null;
                }
                if (component is MapObject map && string.Equals(map.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase)) map.DataSourceName = null;
                if (component is MatrixObject matrix && string.Equals(matrix.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase)) matrix.DataSourceName = null;
                if (component is SubreportObject subreport && string.Equals(subreport.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase)) subreport.DataSourceName = null;
            }
        }
        Report.DataRelations.RemoveAll(relation => string.Equals(relation.ParentDataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(relation.ChildDataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase));
        ClearOrphanedDialogLinks();
        MarkChanged();
    }

    /// <summary>向当前报告的数据源添加字段；失效/外部源回调忽略，不改对象或撤销历史。</summary>
    /// <param name="dataSource">当前报告实际持有的数据源，禁用源仍可维护。</param>
    public void AddDataField(ReportDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        if (!Report.DataSources.Contains(dataSource)) return;
        CaptureEditSnapshot();
        int index = dataSource.Fields.Count + 1;
        dataSource.Fields.Add(new ReportDataField { Name = $"Field{index}", DisplayName = $"字段 {index}" });
        MarkChanged();
    }

    /// <summary>更新当前报告实际持有的字段；失效/外部实例不执行委托，不按同名字段猜目标。</summary>
    /// <param name="field">当前数据源中的实际字段，禁用字段仍可维护。</param>
    /// <param name="update">通过归属检查后执行的同步更新，不用于任意外部对象授权。</param>
    public void UpdateDataField(ReportDataField field, Action<ReportDataField> update)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(update);
        // 撤销/切换模板可能重建同名对象；必须在捕获历史和执行委托之前检查实际树归属。
        if (!Report.DataSources.Any(source => source.Fields.Contains(field))) return;
        CaptureEditSnapshot();
        update(field);
        MarkChanged();
    }

    /// <summary>删除当前报告中确属指定源的字段；失效或配错源的回调不生成空撤销。</summary>
    /// <param name="dataSource">当前报告实际持有的数据源。</param>
    /// <param name="field">该源中的实际字段实例。</param>
    public void RemoveDataField(ReportDataSource dataSource, ReportDataField field)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(field);
        if (!Report.DataSources.Contains(dataSource) || !dataSource.Fields.Contains(field)) return;
        CaptureEditSnapshot();
        dataSource.Fields.Remove(field);
        MarkChanged();
    }

    /// <summary>把数据字段作为文本表达式添加到当前编辑容器；没有容器上下文时添加到当前 Band。</summary>
    public void AddDataFieldText(ReportDataSource dataSource, ReportDataField field)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(field);
        if (SelectedBand is null || !CanPlaceDataField(dataSource, field, SelectedBand)) return;
        var owner = SelectedComponent as ContainerObject
            ?? (SelectedComponent is null ? null : FindOwningContainer(SelectedComponent));
        var settings = SelectedPage?.Settings;
        double width = owner?.Width ?? (settings is null ? 190 : settings.Width - settings.LeftMargin - settings.RightMargin);
        var text = CreateDataFieldText(field, 0, 0, dataSource);
        if (!TryPlaceField(text, owner?.Components ?? SelectedBand.Components, width, owner?.Height ?? SelectedBand.Height))
        {
            SetError("当前区域没有足够的空间。请增大报表带或容器，或拖动字段指定放置位置。");
            return;
        }
        AddComponent(text, owner, useSelectionContainer: false, fieldSource: dataSource);
    }

    /// <summary>
    /// 把多个字段按纵向列表批量放入当前 Band，超出可用高度时自动换列。
    /// </summary>
    /// <param name="dataSource">字段所属数据源。</param>
    /// <param name="fields">待放置字段集合。</param>
    /// <param name="startLeft">起始横坐标，单位为毫米。</param>
    /// <param name="startTop">起始纵坐标，单位为毫米。</param>
    public void AddDataFieldsText(ReportDataSource dataSource, IEnumerable<ReportDataField> fields, double startLeft = 5, double startTop = 5)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(fields);
        AddDataFieldsLayout(fields.Select(field => (dataSource, field)), DesignerDataFieldLayoutKind.FieldList, startLeft, startTop);
    }

    /// <summary>按指定模板批量生成字段组件，整批共享一次撤销。仅未绑定的数据带需要先明确唯一的行源。</summary>
    /// <param name="selections">数据源与字段配对集合。</param>
    /// <param name="layoutKind">需要生成的布局模板。</param>
    /// <param name="startLeft">目标父区域内起始横坐标，单位为毫米。</param>
    /// <param name="startTop">目标父区域内起始纵坐标，单位为毫米。</param>
    public void AddDataFieldsLayout(IEnumerable<(ReportDataSource DataSource, ReportDataField Field)> selections, DesignerDataFieldLayoutKind layoutKind, double startLeft = 5, double startTop = 5)
    {
        ArgumentNullException.ThrowIfNull(selections);
        if (SelectedBand is null) return;
        List<(ReportDataSource DataSource, ReportDataField Field)> valid = selections
            .Where(item => item.DataSource is not null && item.Field is not null && !string.IsNullOrWhiteSpace(item.Field.Name))
            .DistinctBy(item => (item.DataSource, item.Field))
            .ToList();
        if (valid.Count == 0) return;

        // 混合字段可以共用已有行源，但不能按选择顺序猜哪张表决定数据带的重复次数。
        ReportDataSource[] sources = valid.Select(item => item.DataSource).Distinct().ToArray();
        bool bindFirstSource = SelectedBand.Kind == ReportBandKind.Data && string.IsNullOrWhiteSpace(SelectedBand.DataSourceName);
        if (bindFirstSource && sources.Length != 1)
        {
            SetError("当前数据带尚未绑定，请先选择一个数据源决定逐行打印的记录，再添加多表字段。");
            return;
        }
        if (valid.Any(item => !CanPlaceDataField(item.DataSource, item.Field, SelectedBand))) return;

        ContainerObject? targetContainer = SelectedComponent as ContainerObject
            ?? (SelectedComponent is null ? null : FindOwningContainer(SelectedComponent));
        IList<ReportComponent> target = targetContainer?.Components ?? SelectedBand.Components;
        double targetWidth = targetContainer?.Width ?? Math.Max(20, (SelectedPage?.Settings.Width ?? 210) - (SelectedPage?.Settings.LeftMargin ?? 10) - (SelectedPage?.Settings.RightMargin ?? 10));
        double targetHeight = targetContainer?.Height ?? SelectedBand.Height;
        startLeft = Math.Clamp(startLeft, 0, Math.Max(0, targetWidth - 5));
        startTop = Math.Clamp(startTop, 0, Math.Max(0, targetHeight - 4));

        CaptureEditSnapshot();
        List<ReportComponent> created = layoutKind switch
        {
            DesignerDataFieldLayoutKind.LabelValue => CreateLabelValueFieldLayout(valid, target, targetWidth, targetHeight, startLeft, startTop),
            DesignerDataFieldLayoutKind.Table => CreateTableFieldLayout(valid, target, targetWidth, targetHeight, startLeft, startTop),
            _ => CreateFieldListLayout(valid, target, targetHeight, startLeft, startTop),
        };
        if (created.Count == 0) return;

        if (bindFirstSource) SelectedBand.DataSourceName = sources[0].Name;
        _selectedComponents.Clear();
        _selectedComponents.AddRange(created);
        SelectedComponent = created[^1];
        StatusMessage = $"已按“{GetDataFieldLayoutName(layoutKind)}”模板放置 {valid.Count} 个字段。";
        MarkChanged();
    }

    /// <summary>将报表默认打印机作为一次元数据编辑保存。编辑期间不访问本机设备，也不更改系统默认值。</summary>
    /// <param name="value">打印端的队列名称。保留名称中的空格，清空时取消模板指定的队列。</param>
    internal void UpdateDefaultPrinterName(string? value)
    {
        string? name = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (Report.DefaultPrinterName == name) return;
        UpdateReportMetadata(report => report.DefaultPrinterName = name);
    }

    /// <summary>更新报表级作者、说明、最大准备页数等元数据，并记录单步撤销。</summary>
    /// <param name="update">对当前报表执行的元数据修改。</param>
    public void UpdateReportMetadata(Action<ReportDocument> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        CaptureEditSnapshot();
        update(Report);
        MarkChanged();
    }

    /// <summary>创建只包含字段值的紧凑列表，并按父区域高度自动换列。</summary>
    private List<ReportComponent> CreateFieldListLayout(IReadOnlyList<(ReportDataSource DataSource, ReportDataField Field)> fields, IList<ReportComponent> target, double targetHeight, double startLeft, double startTop)
    {
        const double fieldWidth = 45;
        const double fieldHeight = 8;
        const double verticalGap = 2;
        const double horizontalGap = 5;
        int rowsPerColumn = Math.Max(1, (int)Math.Floor((Math.Max(fieldHeight, targetHeight - startTop) + verticalGap) / (fieldHeight + verticalGap)));
        List<ReportComponent> created = [];
        for (int index = 0; index < fields.Count; index++)
        {
            TextObject component = CreateDataFieldText(fields[index].Field, startLeft + index / rowsPerColumn * (fieldWidth + horizontalGap), startTop + index % rowsPerColumn * (fieldHeight + verticalGap), fields[index].DataSource);
            target.Add(component);
            created.Add(component);
        }
        return created;
    }

    /// <summary>创建标签和值成对的表单布局，标签使用字段显示名，值按目标带和来源表生成引用。</summary>
    private List<ReportComponent> CreateLabelValueFieldLayout(IReadOnlyList<(ReportDataSource DataSource, ReportDataField Field)> fields, IList<ReportComponent> target, double targetWidth, double targetHeight, double startLeft, double startTop)
    {
        const double labelWidth = 28;
        const double valueWidth = 50;
        const double rowHeight = 8;
        const double horizontalGap = 2;
        const double verticalGap = 2;
        const double columnGap = 7;
        double pairWidth = Math.Min(labelWidth + horizontalGap + valueWidth, Math.Max(20, targetWidth - startLeft));
        double actualValueWidth = Math.Max(10, pairWidth - labelWidth - horizontalGap);
        int rowsPerColumn = Math.Max(1, (int)Math.Floor((Math.Max(rowHeight, targetHeight - startTop) + verticalGap) / (rowHeight + verticalGap)));
        List<ReportComponent> created = [];
        for (int index = 0; index < fields.Count; index++)
        {
            int column = index / rowsPerColumn;
            int row = index % rowsPerColumn;
            double left = startLeft + column * (pairWidth + columnGap);
            double top = startTop + row * (rowHeight + verticalGap);
            string displayName = string.IsNullOrWhiteSpace(fields[index].Field.DisplayName) ? fields[index].Field.Name : fields[index].Field.DisplayName;
            TextObject label = new() { Name = CreateComponentName("Label"), Text = $"{displayName}：", Left = left, Top = top, Width = labelWidth, Height = rowHeight, HorizontalAlignment = TextHorizontalAlignment.Right };
            TextObject value = CreateDataFieldText(fields[index].Field, left + labelWidth + horizontalGap, top, fields[index].DataSource);
            value.Width = actualValueWidth;
            target.Add(label);
            target.Add(value);
            created.Add(label);
            created.Add(value);
        }
        return created;
    }

    /// <summary>按选择顺序生成一张表。每列独立限定字段来源，表格随所属数据带重复，不按来源拆成多张表。</summary>
    private List<ReportComponent> CreateTableFieldLayout(IReadOnlyList<(ReportDataSource DataSource, ReportDataField Field)> fields, IList<ReportComponent> target, double targetWidth, double targetHeight, double startLeft, double startTop)
    {
        double width = Math.Min(Math.Max(60, fields.Count * 32d), Math.Max(20, targetWidth - startLeft));
        double columnWidth = width / fields.Count;
        TableObject table = new()
        {
            Name = CreateComponentName("Table"), Left = startLeft, Top = Math.Min(startTop, Math.Max(0, targetHeight - 16)), Width = width, Height = 16, RepeatHeader = true,
            Columns = fields.Select((_, index) => new TableColumn { Name = $"Column{index + 1}", Width = columnWidth }).ToList(),
            Rows =
            [
                new TableRow { Height = 8, Cells = fields.Select(item => new TableCell { Text = string.IsNullOrWhiteSpace(item.Field.DisplayName) ? item.Field.Name : item.Field.DisplayName, Bold = true, Background = "#e9eff8", HorizontalAlignment = TextHorizontalAlignment.Center, VerticalAlignment = TextVerticalAlignment.Center, BorderLines = ReportBorderLines.All, BorderColor = "#94a3b8" }).ToList() },
                new TableRow { Height = 8, Cells = fields.Select(item => new TableCell { Expression = DesignerExpressionCatalog.FieldSnippet(item.DataSource, item.Field), VerticalAlignment = TextVerticalAlignment.Center, BorderLines = ReportBorderLines.All, BorderColor = "#cbd5e1" }).ToList() },
            ],
        };
        target.Add(table);
        return [table];
    }

    /// <summary>获取批量字段布局在状态消息中使用的中文名称。</summary>
    private static string GetDataFieldLayoutName(DesignerDataFieldLayoutKind layoutKind) => layoutKind switch
    {
        DesignerDataFieldLayoutKind.LabelValue => "标签/值",
        DesignerDataFieldLayoutKind.Table => "表格",
        _ => "字段列表",
    };
    /// <summary>获取当前是否有等待放入画布的组件工具、数据源或数据字段。</summary>
    public bool HasPendingPaletteItem => _dragTool is not null || _dragDataSource is not null;

    /// <summary>获取当前已选择、等待在画布中绘制的组件工具；拖动数据字段时返回空。</summary>
    public DesignerToolKind? PendingComponentTool => _dragTool;

    /// <summary>记录即将从组件工具箱拖入画布的组件类型。</summary>
    public void BeginComponentToolDrag(DesignerToolKind tool)
    {
        _dragTool = tool;
        _dragDataSource = null;
        _dragDataField = null;
        NotifyChanged();
    }

    /// <summary>记录即将从数据字典拖到 DataBand 的数据源。</summary>
    /// <param name="dataSource">待绑定的数据源。</param>
    public void BeginDataSourceDrag(ReportDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dragTool = null;
        _dragDataField = null;
        _dragDataSource = dataSource;
        if (!dataSource.Enabled || string.IsNullOrWhiteSpace(dataSource.Name))
        {
            _dragDataSource = null;
            StatusMessage = "数据源已禁用或缺少名称，不能绑定到 DataBand。";
        }
        NotifyChanged();
    }

    /// <summary>取消尚未落到 Band 的工具箱拖放，防止后续普通点击误创建组件。</summary>
    public void CancelPaletteDrag()
    {
        if (!HasPendingPaletteItem) return;
        ClearPendingPaletteItem();
        NotifyChanged();
    }

    /// <summary>结束待放置状态，由取消、放置或校验失败的原有通知统一刷新画布。</summary>
    private void ClearPendingPaletteItem()
    {
        _dragTool = null;
        _dragDataSource = null;
        _dragDataField = null;
    }

    /// <summary>把当前工具箱项目放到指定 Band 坐标。</summary>
    /// <param name="band">接收组件的 Band。</param>
    /// <param name="left">放置点横坐标，单位为毫米。</param>
    /// <param name="top">放置点纵坐标，单位为毫米。</param>
    public void DropPaletteItem(ReportBand band, double left, double top)
    {
        PlacePaletteItem(band, null, left, top, null, null);
    }

    /// <summary>把当前工具箱项目放到指定容器的局部坐标。</summary>
    /// <param name="band">容器所属 Band。</param>
    /// <param name="container">接收组件的直接父容器。</param>
    /// <param name="left">容器局部横坐标，单位为毫米。</param>
    /// <param name="top">容器局部纵坐标，单位为毫米。</param>
    public void DropPaletteItem(ReportBand band, ContainerObject container, double left, double top)
    {
        PlacePaletteItem(band, container, left, top, null, null);
    }

    /// <summary>按用户在 Band 中拖出的矩形创建当前工具箱项目。</summary>
    /// <param name="band">接收组件的 Band。</param>
    /// <param name="left">矩形左坐标，单位为毫米。</param>
    /// <param name="top">矩形顶坐标，单位为毫米。</param>
    /// <param name="width">矩形宽度，单位为毫米。</param>
    /// <param name="height">矩形高度，单位为毫米。</param>
    public void DrawPaletteItem(ReportBand band, double left, double top, double width, double height)
    {
        PlacePaletteItem(band, null, left, top, width, height);
    }

    /// <summary>按用户在容器中拖出的局部矩形创建当前工具箱项目。</summary>
    /// <param name="band">容器所属 Band。</param>
    /// <param name="container">接收组件的直接父容器。</param>
    /// <param name="left">容器局部矩形左坐标，单位为毫米。</param>
    /// <param name="top">容器局部矩形顶坐标，单位为毫米。</param>
    /// <param name="width">矩形宽度，单位为毫米。</param>
    /// <param name="height">矩形高度，单位为毫米。</param>
    public void DrawPaletteItem(ReportBand band, ContainerObject container, double left, double top, double width, double height)
    {
        PlacePaletteItem(band, container, left, top, width, height);
    }

    /// <summary>统一处理默认尺寸放置和拖绘尺寸放置，确保两种入口共享撤销、吸附与边界约束。</summary>
    private void PlacePaletteItem(ReportBand band, ContainerObject? ownerContainer, double left, double top, double? width, double? height)
    {
        ArgumentNullException.ThrowIfNull(band);
        if (ownerContainer is not null && !ContainsComponent(band.Components, ownerContainer))
            throw new ArgumentException("目标容器不属于指定 Band。", nameof(ownerContainer));
        if (_dragTool is null)
        {
            if (_dragDataField is null)
            {
                BindDataSourceToBand(_dragDataSource, band);
                return;
            }

            ReportComponent? previousSelection = SelectedComponent;
            DropDataField(band, ownerContainer, left, top);
            // 拒绝无效字段后不能沿用旧主选对象继续套用拖绘宽高。
            if (ReferenceEquals(previousSelection, SelectedComponent)) return;
            if (SelectedComponent is not null && width.HasValue && height.HasValue)
            {
                double drawnWidth = IsGridSnapEnabled ? SnapToGrid(width.Value) : width.Value;
                double drawnHeight = IsGridSnapEnabled ? SnapToGrid(height.Value) : height.Value;
                // DropDataField 已完成位置吸附，尺寸覆盖不能再用原始坐标把组件移回非网格点。
                ApplyComponentBounds(SelectedComponent, SelectedComponent.Left, SelectedComponent.Top, drawnWidth, drawnHeight, placingField: true);
                MarkChanged();
            }
            return;
        }

        SelectBand(band);
        DesignerToolKind tool = _dragTool.Value;
        _dragTool = null;
        AddToolComponent(tool);
        if (SelectedComponent is null) return;

        if (ownerContainer is not null)
        {
            // AddToolComponent 已创建唯一名称、选择和单次撤销快照；这里只改变直接父集合，不能再捕获快照。
            band.Components.Remove(SelectedComponent);
            ownerContainer.Components.Add(SelectedComponent);
        }

        if (IsGridSnapEnabled)
        {
            left = SnapToGrid(left);
            top = SnapToGrid(top);
        }
        double targetWidth = width.HasValue && IsGridSnapEnabled ? SnapToGrid(width.Value) : width ?? SelectedComponent.Width;
        double targetHeight = height.HasValue && IsGridSnapEnabled ? SnapToGrid(height.Value) : height ?? SelectedComponent.Height;
        if (SelectedComponent is LineObject line && width.HasValue && height.HasValue)
        {
            // 直线从按下点向松开点绘制，越过边界时只裁剪终点。水平与垂直线默认保持轴向。
            double limitX = ownerContainer?.Width ?? SelectedPage?.Settings.Width ?? 210;
            double limitY = ownerContainer?.Height ?? band.Height;
            left = Math.Clamp(left, 0, limitX);
            top = Math.Clamp(top, 0, limitY);
            targetWidth = Math.Clamp(targetWidth, -left, limitX - left);
            targetHeight = Math.Clamp(targetHeight, -top, limitY - top);
            // 短拖吸附到原点时按单击处理，仍使用实际落点。
            if (targetWidth == 0 && targetHeight == 0) targetWidth = line.Width;
            line.Diagonal = targetWidth != 0 && targetHeight != 0;
        }
        else if (ownerContainer is not null)
        {
            targetWidth = Math.Min(targetWidth, Math.Max(5, ownerContainer.Width - left));
            targetHeight = Math.Min(targetHeight, Math.Max(4, ownerContainer.Height - top));
        }
        ApplyComponentBounds(SelectedComponent, left, top, targetWidth, targetHeight);
        MarkChanged();
    }

    /// <summary>更新字段内部名称，并级联修正该数据源作用域内的 Band、组件、计算字段和关系引用。</summary>
    /// <param name="dataSource">字段所属数据源。</param>
    /// <param name="field">待改名字段。</param>
    /// <param name="name">新的稳定字段名称。</param>
    public void UpdateDataFieldName(ReportDataSource dataSource, ReportDataField field, string name)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(field);
        if (!Report.DataSources.Contains(dataSource) || !dataSource.Fields.Contains(field))
            throw new ArgumentException("字段不属于指定数据源。", nameof(field));
        string oldName = field.Name;
        string normalizedName = name.Trim();
        if (string.Equals(oldName, normalizedName, StringComparison.Ordinal)) return;
        CaptureEditSnapshot();
        field.Name = normalizedName;
        if (!string.IsNullOrWhiteSpace(oldName) && !string.IsNullOrWhiteSpace(normalizedName))
            RenameDataFieldReferences(dataSource, oldName, normalizedName);
        MarkChanged();
    }

    /// <summary>按数据源作用域更新字段引用，避免同名字段在其他表中被误改。</summary>
    private void RenameDataFieldReferences(ReportDataSource dataSource, string oldName, string newName)
    {
        DesignerExpressionReferences.RenameQualified(Report, dataSource, oldName, newName);
        RenameDialogColumn(dataSource.Name, oldName, newName);
        foreach (ReportDataField sibling in dataSource.Fields)
            sibling.Expression = RenameFieldExpression(sibling.Expression, oldName, newName);
        foreach (ReportDataParameter parameter in dataSource.Parameters)
            parameter.Expression = RenameFieldExpression(parameter.Expression, oldName, newName);

        foreach (ReportBand band in Report.Pages.SelectMany(page => page.Bands))
        {
            bool bandUsesSource = string.Equals(band.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase);
            if (bandUsesSource)
            {
                band.IdColumn = RenameHierarchyField(band.IdColumn, dataSource.Name, oldName, newName);
                band.ParentIdColumn = RenameHierarchyField(band.ParentIdColumn, dataSource.Name, oldName, newName);
                band.DetailKeyExpression = RenameFieldExpression(band.DetailKeyExpression, oldName, newName);
                band.SortExpression = RenameFieldExpression(band.SortExpression, oldName, newName);
                band.FilterExpression = RenameFieldExpression(band.FilterExpression, oldName, newName);
                band.GroupExpression = RenameFieldExpression(band.GroupExpression, oldName, newName);
                foreach (ReportSortDefinition sort in band.Sorts) sort.Expression = RenameFieldExpression(sort.Expression, oldName, newName) ?? string.Empty;
            }
            ReportBand? parentBand = string.IsNullOrWhiteSpace(band.ParentBandName) ? null : Report.Pages.SelectMany(page => page.Bands)
                .FirstOrDefault(candidate => string.Equals(candidate.Name, band.ParentBandName, StringComparison.OrdinalIgnoreCase));
            if (parentBand is not null && string.Equals(parentBand.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase))
                band.ParentKeyExpression = RenameFieldExpression(band.ParentKeyExpression, oldName, newName);

            foreach (ReportComponent component in EnumerateComponents(band.Components))
                RenameComponentFieldReference(component, bandUsesSource, dataSource.Name, oldName, newName);
        }

        foreach (ReportDataRelation relation in Report.DataRelations)
        {
            if (string.Equals(relation.ParentDataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase))
                relation.ParentColumns = RenameColumnList(relation.ParentColumns, oldName, newName);
            if (string.Equals(relation.ChildDataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase))
                relation.ChildColumns = RenameColumnList(relation.ChildColumns, oldName, newName);
        }
    }

    /// <summary>更新组件上的统一 Fields 表达式；显式数据源组件可脱离所在 Band 独立判断作用域。</summary>
    private static void RenameComponentFieldReference(ReportComponent component, bool bandUsesSource, string dataSourceName, string oldName, string newName)
    {
        if (bandUsesSource)
        {
            foreach (ReportConditionalFormat format in component.ConditionalFormats)
                format.Condition = RenameFieldExpression(format.Condition, oldName, newName) ?? string.Empty;
            component.VisibleExpression = RenameFieldExpression(component.VisibleExpression, oldName, newName);
            component.PrintableExpression = RenameFieldExpression(component.PrintableExpression, oldName, newName);
            component.ExportableExpression = RenameFieldExpression(component.ExportableExpression, oldName, newName);
            component.OutlineExpression = RenameFieldExpression(component.OutlineExpression, oldName, newName);
            if (component.Hyperlink is { } link) link.Expression = RenameFieldExpression(link.Expression, oldName, newName);
            if (component is TextObject text) text.Expression = RenameFieldExpression(text.Expression, oldName, newName);
            if (component is BarcodeObject barcode) barcode.Expression = RenameFieldExpression(barcode.Expression, oldName, newName);
            if (component is GaugeObject gauge) gauge.Expression = RenameFieldExpression(gauge.Expression, oldName, newName);
            if (component is RFIDLabel label) RenameRfidFields(label, dataSourceName, oldName, newName);
            if (component is CheckBoxObject checkBox)
            {
                checkBox.Expression = RenameFieldExpression(checkBox.Expression, oldName, newName);
                if (string.Equals(checkBox.DetailKeyField, oldName, StringComparison.OrdinalIgnoreCase)) checkBox.DetailKeyField = newName;
            }
            if (component is RichTextObject richText) richText.Expression = RenameFieldExpression(richText.Expression, oldName, newName);
            if (component is TableObject table)
                foreach (TableCell cell in table.Rows.SelectMany(row => row.Cells))
                {
                    if (cell.AllowExpressions) cell.Expression = RenameFieldExpression(cell.Expression, oldName, newName);
                    foreach (ReportConditionalFormat format in cell.ConditionalFormats)
                        format.Condition = RenameFieldExpression(format.Condition, oldName, newName) ?? string.Empty;
                }
        }
        if (component is ChartObject chart)
            RenameChartFieldReferences(chart, dataSourceName, oldName, newName);
        if (component is MapObject map && string.Equals(map.DataSourceName, dataSourceName, StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(map.KeyField, oldName, StringComparison.OrdinalIgnoreCase)) map.KeyField = newName;
            if (string.Equals(map.ValueField, oldName, StringComparison.OrdinalIgnoreCase)) map.ValueField = newName;
            if (string.Equals(map.LongitudeField, oldName, StringComparison.OrdinalIgnoreCase)) map.LongitudeField = newName;
            if (string.Equals(map.LatitudeField, oldName, StringComparison.OrdinalIgnoreCase)) map.LatitudeField = newName;
        }
        // Matrix空源是运行首表回退，不是继承Band；未知来源不能按宿主字段改写内容。
        if (component is MatrixObject matrix && !string.IsNullOrWhiteSpace(matrix.DataSourceName)
            && string.Equals(matrix.DataSourceName, dataSourceName, StringComparison.OrdinalIgnoreCase))
        {
            matrix.RowExpression = RenameFieldExpression(matrix.RowExpression, oldName, newName);
            matrix.ColumnExpression = RenameFieldExpression(matrix.ColumnExpression, oldName, newName);
            matrix.ValueExpression = RenameFieldExpression(matrix.ValueExpression, oldName, newName);
            foreach (var measure in matrix.RowMeasures)
                measure.ValueExpression = RenameFieldExpression(measure.ValueExpression, oldName, newName);
            matrix.FilterExpression = RenameFieldExpression(matrix.FilterExpression, oldName, newName);
            foreach (MatrixDimensionDefinition dimension in matrix.RowDimensions.Concat(matrix.ColumnDimensions))
                dimension.Expression = RenameFieldExpression(dimension.Expression, oldName, newName) ?? string.Empty;
        }
    }

    /// <summary>替换代码区完整字段令牌或整段简写字段名；字面量/注释保持，插值孔复用产品扫描规则。</summary>
    private static string? RenameFieldExpression(string? expression, string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(expression)) return expression;
        if (string.Equals(expression.Trim(), oldName, StringComparison.OrdinalIgnoreCase)) return newName;
        string pattern = $@"(?<=\[Fields\.){Regex.Escape(oldName)}(?=\.|\])";
        // 新名称仅是数据，不能把美元符号等解释成正则替换指令；不执行或验证脚本。
        return ReportTextExpressionParser.RewriteCode(expression, code =>
            Regex.Replace(code, pattern, _ => newName, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    /// <summary>更新关系的逗号分隔列名，保留复合键中其他列的顺序。</summary>
    private static string RenameColumnList(string columns, string oldName, string newName) => string.Join(",",
        columns.Split(',', StringSplitOptions.TrimEntries).Select(column => string.Equals(column, oldName, StringComparison.OrdinalIgnoreCase) ? newName : column));

    private void AddToolComponent(DesignerToolKind tool)
    {
        switch (tool)
        {
            case DesignerToolKind.Text: AddText(); break;
            case DesignerToolKind.CellularText: AddCellularText(); break;
            case DesignerToolKind.ZipCode: AddZipCode(); break;
            case DesignerToolKind.Picture: AddPicture(); break;
            case DesignerToolKind.Table: AddTable(); break;
            case DesignerToolKind.Barcode: AddBarcode(); break;
            case DesignerToolKind.Map: AddMap(); break;
            case DesignerToolKind.DigitalSignature: AddDigitalSignature(); break;
            case DesignerToolKind.Chart: AddChart(); break;
            case DesignerToolKind.Sparkline: AddSparkline(); break;
            case DesignerToolKind.Gauge: AddGauge(); break;
            case DesignerToolKind.Rfid: AddRfid(); break;
            case DesignerToolKind.Matrix: AddMatrix(); break;
            case DesignerToolKind.Shape: AddShape(); break;
            case DesignerToolKind.Line: AddLine(); break;
            case DesignerToolKind.CheckBox: AddCheckBox(); break;
            case DesignerToolKind.RichText: AddRichText(); break;
            case DesignerToolKind.Subreport: AddSubreport(); break;
            case DesignerToolKind.Container: AddContainer(); break;
            default: throw new ArgumentOutOfRangeException(nameof(tool), tool, "不支持的设计器工具类型。");
        }
    }

    /// <summary>记录即将从字段面板拖入画布的数据字段。</summary>
    public void BeginDataFieldDrag(ReportDataSource dataSource, ReportDataField field)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(field);
        _dragTool = null;
        if (!dataSource.Enabled || !field.Enabled || string.IsNullOrWhiteSpace(field.Name))
        {
            _dragDataSource = null;
            _dragDataField = null;
            StatusMessage = "数据源或字段已禁用，不能拖入画布。";
            NotifyChanged();
            return;
        }
        _dragDataSource = dataSource;
        _dragDataField = field;
        NotifyChanged();
    }

    /// <summary>把数据字典中的数据源绑定到目标 DataBand，并作为单个撤销步骤保存。</summary>
    /// <param name="dataSource">待绑定数据源；为空时仅清理拖动状态。</param>
    /// <param name="band">目标报表带。</param>
    public void BindDataSourceToBand(ReportDataSource? dataSource, ReportBand band)
    {
        ArgumentNullException.ThrowIfNull(band);
        if (dataSource is null)
        {
            CancelPaletteDrag();
            return;
        }
        ClearPendingPaletteItem();
        if (!Report.DataSources.Contains(dataSource) || !dataSource.Enabled || string.IsNullOrWhiteSpace(dataSource.Name))
        {
            StatusMessage = "数据源不可用，未修改 Band 绑定。";
            NotifyChanged();
            return;
        }
        if (band.Kind != ReportBandKind.Data)
        {
            StatusMessage = "数据源只能拖放到数据 Band。";
            NotifyChanged();
            return;
        }
        SelectBand(band);
        if (string.Equals(band.DataSourceName, dataSource.Name, StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = $"数据 Band 已绑定 {dataSource.Name}。";
            NotifyChanged();
            return;
        }
        CaptureEditSnapshot();
        band.DataSourceName = dataSource.Name;
        StatusMessage = $"已将数据源 {dataSource.Name} 绑定到 {band.Name}。";
        MarkChanged();
    }

    /// <summary>把正在拖动的数据字段放到指定 Band 坐标，并生成字段表达式文本。</summary>
    /// <param name="band">接收字段的 Band。</param>
    /// <param name="left">放置点横坐标，单位为毫米。</param>
    /// <param name="top">放置点纵坐标，单位为毫米。</param>
    public void DropDataField(ReportBand band, double left, double top)
    {
        DropDataField(band, null, left, top);
    }

    /// <summary>把正在拖动的数据字段放到指定容器的局部坐标，并生成字段表达式文本。</summary>
    /// <param name="band">容器所属 Band。</param>
    /// <param name="container">接收字段文本的直接父容器。</param>
    /// <param name="left">容器局部横坐标，单位为毫米。</param>
    /// <param name="top">容器局部纵坐标，单位为毫米。</param>
    public void DropDataField(ReportBand band, ContainerObject? container, double left, double top)
    {
        ArgumentNullException.ThrowIfNull(band);
        if (_dragDataSource is not { } source || _dragDataField is not { } field) return;
        if (container is not null && !ContainsComponent(band.Components, container))
            throw new ArgumentException("目标容器不属于指定 Band。", nameof(container));
        // 工具箱在窗口捕获阶段接管松手，画布只能在校验或新增发出的状态通知中移除放置提示。
        ClearPendingPaletteItem();
        if (!CanPlaceDataField(source, field, band)) return;
        if (SelectedBand != band) SelectBand(band);
        if (IsGridSnapEnabled) { left = SnapToGrid(left); top = SnapToGrid(top); }
        TextObject textObject = CreateDataFieldText(field, left, top, source);
        AddComponent(textObject, container, useSelectionContainer: false, fieldSource: source);
    }

    private TextObject CreateDataFieldText(ReportDataField field, double left, double top, ReportDataSource source) => new()
    {
        Name = CreateComponentName("Text"),
        Text = string.IsNullOrWhiteSpace(field.DisplayName) ? field.Name : field.DisplayName,
        Expression = DesignerExpressionCatalog.FieldSnippet(source, field),
        Left = left, Top = top, Width = 45, Height = 8,
    };

    /// <summary>
    /// 更新数据源名称。
    /// </summary>
    /// <param name="dataSource">数据源定义。</param>
    /// <param name="name">数据源名称。</param>
    public void UpdateDataSourceName(ReportDataSource dataSource, string name)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        CaptureEditSnapshot();
        string oldName = dataSource.Name;
        if (!string.Equals(oldName, name, StringComparison.Ordinal))
        {
            // Name 是运行时稳定标识；设计器改名时必须同步所有引用，Alias 仅负责显示，不能参与关联。
            DesignerExpressionReferences.RenameQualified(Report, dataSource, null, name);
            RenameDialogColumn(oldName, null, name);
            dataSource.Name = name;
            foreach (ReportBand band in Report.Pages.SelectMany(page => page.Bands))
            {
                if (string.Equals(band.DataSourceName, oldName, StringComparison.OrdinalIgnoreCase))
                {
                    band.IdColumn = RenameHierarchySource(band.IdColumn, oldName, name);
                    band.ParentIdColumn = RenameHierarchySource(band.ParentIdColumn, oldName, name);
                    band.DataSourceName = name;
                }
                foreach (ReportComponent component in EnumerateComponents(band.Components))
                {
                    if (component is ChartObject chart)
                    {
                        if (string.Equals(chart.DataSourceName, oldName, StringComparison.OrdinalIgnoreCase)) chart.DataSourceName = name;
                        foreach (ChartSeriesDefinition series in chart.Series.Where(series => string.Equals(series.DataSourceName, oldName, StringComparison.OrdinalIgnoreCase))) series.DataSourceName = name;
                    }
                    if (component is MapObject map && string.Equals(map.DataSourceName, oldName, StringComparison.OrdinalIgnoreCase)) map.DataSourceName = name;
                    if (component is MatrixObject matrix && string.Equals(matrix.DataSourceName, oldName, StringComparison.OrdinalIgnoreCase)) matrix.DataSourceName = name;
                    if (component is SubreportObject subreport && string.Equals(subreport.DataSourceName, oldName, StringComparison.OrdinalIgnoreCase)) subreport.DataSourceName = name;
                }
            }
            foreach (ReportDataRelation relation in Report.DataRelations)
            {
                if (string.Equals(relation.ParentDataSourceName, oldName, StringComparison.OrdinalIgnoreCase)) relation.ParentDataSourceName = name;
                if (string.Equals(relation.ChildDataSourceName, oldName, StringComparison.OrdinalIgnoreCase)) relation.ChildDataSourceName = name;
            }
        }
        MarkChanged();
    }

    /// <summary>更新数据源显示和宿主注册元数据，不改变 Band、Relation 等内部引用。</summary>
    /// <param name="dataSource">要更新的数据源。</param>
    /// <param name="update">仅修改 Alias、Enabled、ReferenceName 等元数据的委托。</param>
    public void UpdateDataSourceMetadata(ReportDataSource dataSource, Action<ReportDataSource> update)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(update);
        CaptureEditSnapshot();
        update(dataSource);
        MarkChanged();
    }

    /// <summary>
    /// 更新数据源类型。
    /// </summary>
    /// <param name="dataSource">数据源定义。</param>
    /// <param name="kind">数据源类型。</param>
    public void UpdateDataSourceKind(ReportDataSource dataSource, ReportDataSourceKind kind)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        CaptureEditSnapshot();
        dataSource.Kind = kind;
        MarkChanged();
    }

    /// <summary>
    /// 更新数据源内容或连接信息。
    /// </summary>
    /// <param name="dataSource">数据源定义。</param>
    /// <param name="source">数据源内容或连接信息。</param>
    public void UpdateDataSourceSource(ReportDataSource dataSource, string source)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        CaptureEditSnapshot();
        dataSource.Source = source;
        MarkChanged();
    }

    /// <summary>更新数据源是否调用存储过程。</summary>
    public void UpdateDataSourceStoredProcedure(ReportDataSource dataSource, bool isStoredProcedure)
    {
        ArgumentNullException.ThrowIfNull(dataSource); CaptureEditSnapshot(); dataSource.IsStoredProcedure = isStoredProcedure; MarkChanged();
    }
    /// <summary>更新数据源引用的连接名称。</summary>
    public void UpdateDataSourceConnection(ReportDataSource dataSource, string? connectionName)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        CaptureEditSnapshot();
        dataSource.ConnectionName = string.IsNullOrWhiteSpace(connectionName) ? null : connectionName;
        MarkChanged();
    }

    /// <summary>更新数据源对应的原始表或视图名称。</summary>
    public void UpdateDataSourceTableName(ReportDataSource dataSource, string? tableName)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        CaptureEditSnapshot();
        dataSource.TableName = string.IsNullOrWhiteSpace(tableName) ? null : tableName;
        MarkChanged();
    }
    /// <summary>
    /// 更新数据源查询语句或 JSON 路径。
    /// </summary>
    /// <param name="dataSource">数据源定义。</param>
    /// <param name="query">查询语句或 JSON 路径。</param>
    public void UpdateDataSourceQuery(ReportDataSource dataSource, string? query)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        CaptureEditSnapshot();
        dataSource.Query = string.IsNullOrWhiteSpace(query) ? null : query;
        MarkChanged();
    }

    /// <summary>
    /// 更新图片来源类型。
    /// </summary>
    /// <param name="picture">图片组件。</param>
    /// <param name="sourceKind">图片来源类型。</param>
    public void UpdatePictureSourceKind(PictureObject picture, PictureSourceKind sourceKind)
    {
        ArgumentNullException.ThrowIfNull(picture);
        CaptureEditSnapshot();
        picture.SourceKind = sourceKind;
        MarkChanged();
    }

    /// <summary>
    /// 更新图片缩放方式。
    /// </summary>
    /// <param name="picture">图片组件。</param>
    /// <param name="sizeMode">图片缩放方式。</param>
    public void UpdatePictureSizeMode(PictureObject picture, PictureSizeMode sizeMode)
    {
        ArgumentNullException.ThrowIfNull(picture);
        CaptureEditSnapshot();
        picture.SizeMode = sizeMode;
        MarkChanged();
    }

    /// <summary>添加矩形形状组件。</summary>
    public void AddShape() => AddComponent(new ShapeObject { Name = CreateComponentName("Shape"), Left = 10, Top = 6, Width = 40, Height = 20, FillColor = "#f3f4f6" });

    /// <summary>
    /// 添加一个空容器；若当前正在编辑另一容器，则新容器成为其直接子对象。
    /// </summary>
    public void AddContainer() => AddComponent(new ContainerObject
    {
        Name = CreateComponentName("Container"),
        Left = 10,
        Top = 6,
        Width = 60,
        Height = 30,
        BorderLines = ReportBorderLines.All,
        BorderColor = "#94a3b8",
    });

    /// <summary>添加直线组件。</summary>
    public void AddLine() => AddComponent(new LineObject { Name = CreateComponentName("Line"), Left = 10, Top = 6, Width = 50, Height = 0, Diagonal = false });

    /// <summary>添加复选框组件。</summary>
    public void AddCheckBox() => AddComponent(new CheckBoxObject { Name = CreateComponentName("CheckBox"), Left = 10, Top = 6, Width = 35, Height = 8 });

    /// <summary>添加富文本组件。</summary>
    public void AddRichText() => AddComponent(new RichTextObject { Name = CreateComponentName("RichText"), Content = "<b>富文本</b>", Left = 10, Top = 6, Width = 60, Height = 20 });
    /// <summary>添加一个具有唯一名称的全局报表样式。</summary>
    public void AddReportStyle()
    {
        CaptureEditSnapshot();
        string name = CreateUniqueReportStyleName("Style1");
        Report.Styles.Add(new ReportStyle { Name = name });
        StatusMessage = $"已添加样式“{name}”。";
        MarkChanged();
    }

    /// <summary>更新指定全局样式，并将修改纳入撤销栈。</summary>
    public void UpdateReportStyle(ReportStyle style, Action<ReportStyle> update)
    {
        ArgumentNullException.ThrowIfNull(style); ArgumentNullException.ThrowIfNull(update);
        CaptureEditSnapshot(); update(style); MarkChanged();
    }

    /// <summary>安全重命名全局样式，并递归同步容器内外全部组件的样式引用。</summary>
    /// <param name="style">待重命名的样式。</param>
    /// <param name="name">用户输入的新名称。</param>
    public void RenameReportStyle(ReportStyle style, string name)
    {
        ArgumentNullException.ThrowIfNull(style);
        string normalized = name.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            StatusMessage = "样式名称不能为空。";
            NotifyChanged();
            return;
        }
        if (Report.Styles.Any(item => !ReferenceEquals(item, style) && string.Equals(item.Name, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"样式名称“{normalized}”已存在。";
            NotifyChanged();
            return;
        }
        if (string.Equals(style.Name, normalized, StringComparison.Ordinal)) return;

        CaptureEditSnapshot();
        string oldName = style.Name;
        style.Name = normalized;
        foreach (ReportComponent component in EnumerateComponents(Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)))
        {
            if (string.Equals(component.StyleName, oldName, StringComparison.OrdinalIgnoreCase)) component.StyleName = normalized;
        }
        StatusMessage = $"已将样式“{oldName}”重命名为“{normalized}”，并同步组件引用。";
        MarkChanged();
    }

    /// <summary>复制指定样式并生成不冲突的名称，便于从现有视觉规范派生新样式。</summary>
    /// <param name="style">作为复制来源的样式。</param>
    public void DuplicateReportStyle(ReportStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        CaptureEditSnapshot();
        string name = CreateUniqueReportStyleName($"{style.Name} 副本");
        Report.Styles.Add(new ReportStyle
        {
            Name = name,
            FontFamily = style.FontFamily,
            FontSize = style.FontSize,
            Foreground = style.Foreground,
            Background = style.Background,
            Bold = style.Bold,
            Italic = style.Italic,
            Underline = style.Underline,
            BorderLines = style.BorderLines,
            BorderColor = style.BorderColor,
            BorderWidth = style.BorderWidth,
            ApplyFont = style.ApplyFont,
            ApplyTextFill = style.ApplyTextFill,
            ApplyFill = style.ApplyFill,
            ApplyBorder = style.ApplyBorder,
        });
        StatusMessage = $"已复制样式“{style.Name}”为“{name}”。";
        MarkChanged();
    }

    /// <summary>把指定样式应用到全部选中组件，并清除会遮蔽命名样式的内联字体和颜色。</summary>
    /// <param name="style">需要应用的全局样式。</param>
    public void ApplyReportStyle(ReportStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (_selectedComponents.Count == 0) return;
        CaptureEditSnapshot();
        foreach (ReportComponent component in _selectedComponents)
        {
            component.StyleName = style.Name;
            ClearInlineStyle(component, style);
        }
        StatusMessage = $"已将样式“{style.Name}”应用到 {_selectedComponents.Count} 个组件。";
        MarkChanged();
    }

    /// <summary>从当前组件的最终外观创建全局样式，并让全部选中组件改为继承该样式。</summary>
    public void CreateReportStyleFromSelection()
    {
        ReportComponent? component = SelectedComponent;
        if (component is null) return;
        ReportStyle? inherited = FindComponentStyle(component, Report.Styles);
        CaptureEditSnapshot();
        string name = CreateUniqueReportStyleName($"{component.Name} 样式");
        ReportStyle created = new()
        {
            Name = name,
            FontFamily = component.FontFamily ?? (inherited?.ApplyFont == true ? inherited.FontFamily : "Arial"),
            FontSize = component.FontSize ?? (inherited?.ApplyFont == true ? inherited.FontSize : 10),
            Foreground = component.Foreground ?? inherited?.Foreground ?? "#000000",
            Background = component.Background ?? inherited?.Background,
            Bold = component.Bold ?? (inherited?.ApplyFont == true && inherited.Bold),
            Italic = component.Italic ?? (inherited?.ApplyFont == true && inherited.Italic),
            Underline = component is TextObject text && text.ResolveUnderline(inherited),
            BorderLines = component.BorderLines != ReportBorderLines.None ? component.BorderLines : inherited?.BorderLines ?? ReportBorderLines.None,
            BorderColor = component.BorderLines != ReportBorderLines.None ? component.BorderColor : inherited?.BorderColor ?? "#000000",
            BorderWidth = component.BorderLines != ReportBorderLines.None ? component.BorderWidth : inherited?.BorderWidth ?? 1,
        };
        Report.Styles.Add(created);
        foreach (ReportComponent selected in _selectedComponents)
        {
            selected.StyleName = created.Name;
            ClearInlineStyle(selected, created);
        }
        StatusMessage = $"已从“{component.Name}”创建并应用样式“{name}”。";
        MarkChanged();
    }

    /// <summary>删除全局样式，并清除所有组件对该样式的引用。</summary>
    public void RemoveReportStyle(ReportStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        CaptureEditSnapshot();
        Report.Styles.Remove(style);
        foreach (ReportComponent component in EnumerateComponents(Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)))
        {
            if (string.Equals(component.StyleName, style.Name, StringComparison.OrdinalIgnoreCase)) component.StyleName = null;
        }
        StatusMessage = $"已删除样式“{style.Name}”并清理全部组件引用。";
        MarkChanged();
    }

    /// <summary>生成与当前样式库不冲突的名称；名称比较与模板校验保持大小写不敏感。</summary>
    private string CreateUniqueReportStyleName(string preferredName)
    {
        string root = string.IsNullOrWhiteSpace(preferredName) ? "Style" : preferredName.Trim();
        string candidate = root;
        for (int suffix = 2; Report.Styles.Any(style => string.Equals(style.Name, candidate, StringComparison.OrdinalIgnoreCase)); suffix++) candidate = $"{root} {suffix}";
        return candidate;
    }

    /// <summary>清除会覆盖命名样式的内联外观，使样式卡应用结果在画布和导出端一致。</summary>
    private static void ClearInlineStyle(ReportComponent component, ReportStyle style)
    {
        if (style.ApplyFont)
        {
            component.FontFamily = null;
            component.FontSize = null;
            component.Bold = null;
            component.Italic = null;
            if (component is TextObject text and not (CellularTextObject or ZipCodeObject))
            {
                text.Underline = false;
                text.SuppressStyleUnderline = false;
            }
        }
        if (style.ApplyTextFill) component.Foreground = null;
        if (style.ApplyFill) component.Background = null;
        if (style.ApplyBorder)
        {
            component.BorderLines = ReportBorderLines.None;
            component.BorderColor = "#000000";
            component.BorderWidth = 1;
        }
    }
    /// <summary>
    /// 添加文本组件。
    /// </summary>
    public void AddText()
    {
        AddComponent(new TextObject
        {
            Name = CreateComponentName("Text"),
            Text = "文本",
            Left = 10,
            Top = 6,
            Width = 45,
            Height = 8,
        });
    }

    /// <summary>
    /// 添加图片组件。
    /// </summary>
    public void AddPicture()
    {
        AddComponent(new PictureObject
        {
            Name = CreateComponentName("Picture"),
            Source = "图片",
            Left = 65,
            Top = 5,
            Width = 35,
            Height = 24,
        });
    }

    /// <summary>
    /// 添加表格组件。
    /// </summary>
    public void AddTable()
    {
        string? source = GetSelectedRowExpressionContext().DataSourceName ?? DefaultComponentSource();
        TableObject table = new()
        {
            Name = CreateComponentName("Table"),
            Left = 10,
            Top = 20,
            Width = 120,
            Height = 24,
            Columns =
            [
                new TableColumn { Name = "Column1", Width = 40 },
                new TableColumn { Name = "Column2", Width = 40 },
                new TableColumn { Name = "Column3", Width = 40 },
            ],
        };

        table.Rows.Add(new TableRow
        {
            // 新建表两行合计24mm，与默认外框一致，避免HTML按100%拉伸而运行时仍按默认8mm行高。
            Height = 12,
            Cells =
            [
                new TableCell { Text = "列 1" },
                new TableCell { Text = "列 2" },
                new TableCell { Text = "列 3" },
            ],
        });

        table.Rows.Add(new TableRow
        {
            Height = 12,
            Cells =
            [
                new TableCell { Expression = DesignerExpressionCatalog.FieldReference(source, "Name") },
                new TableCell { Expression = DesignerExpressionCatalog.FieldReference(source, "Quantity") },
                new TableCell { Expression = DesignerExpressionCatalog.FieldReference(source, "Amount") },
            ],
        });

        AddComponent(table);
    }

    /// <summary>
    /// 添加条码组件。
    /// </summary>
    public void AddBarcode()
    {
        AddComponent(new BarcodeObject
        {
            Name = CreateComponentName("Barcode"),
            Value = "1234567890",
            Left = 10,
            Top = 48,
            Width = 60,
            Height = 18,
        });
    }

    /// <summary>
    /// 添加图表组件。
    /// </summary>
    public void AddChart()
    {
        string? source = DefaultComponentSource();
        // 无架构的示例数据沿用原有默认值。已有字段字典时，不为用户的数据源生成不存在的引用。
        bool hasSchema = source is not null && Report.FindDataSource(source)?.Fields.Count > 0;
        string[] fields = ChartFields(source);
        string category = DesignerExpressionCatalog.FieldReference(source, "Name");
        string value = DesignerExpressionCatalog.FieldReference(source, "Amount");
        AddComponent(new ChartObject
        {
            Name = CreateComponentName("Chart"),
            Title = !hasSchema && source is not null ? "销售趋势" : "图表",
            DataSourceName = source,
            CategoryExpression = hasSchema && !fields.Contains(category) ? string.Empty : category,
            ValueExpression = hasSchema && !fields.Contains(value) ? string.Empty : value,
            Left = 80,
            Top = 38,
            Width = 80,
            Height = 38,
        });
    }

    /// <summary>
    /// 添加 Matrix 交叉表组件。
    /// </summary>
    public void AddMatrix()
    {
        string? source = DefaultComponentSource();
        AddComponent(new MatrixObject
        {
            Name = CreateComponentName("Matrix"),
            DataSourceName = source,
            RowExpression = DesignerExpressionCatalog.FieldReference(source, "Category"),
            ColumnExpression = DesignerExpressionCatalog.FieldReference(source, "Month"),
            ValueExpression = DesignerExpressionCatalog.FieldReference(source, "Amount"),
            CornerText = "分类",
            Left = 10,
            Top = 38,
            Width = 120,
            Height = 40,
        });
    }

    /// <summary>添加逐字符分格文本组件，默认使用自动格尺寸。</summary>
    public void AddCellularText()
    {
        AddComponent(new CellularTextObject
        {
            Name = CreateComponentName("CellularText"),
            Text = "分格文本",
            Left = 10,
            Top = 6,
            Width = 60,
            Height = 10,
        });
    }

    /// <summary>添加邮编分段组件，默认采用 FastReport 的六位数字、格框和顶部识别标记。</summary>
    public void AddZipCode()
    {
        AddComponent(new ZipCodeObject
        {
            Name = CreateComponentName("ZipCode"),
            Text = "123456",
            Left = 10,
            Top = 6,
            Width = 54,
            Height = 12,
        });
    }

    /// <summary>
    /// 添加子报表组件。
    /// </summary>
    public void AddSubreport()
    {
        AddComponent(new SubreportObject
        {
            Name = CreateComponentName("Subreport"),
            TemplateReference = "subreport.artsreport.json",
            Left = 10,
            Top = 72,
            Width = 90,
            Height = 20,
        });
    }

    /// <summary>
    /// 删除当前选中组件。
    /// </summary>
    public void DeleteSelectedComponent()
    {
        if (SelectedBand is null || SelectedComponent is null || _selectedComponents.All(component => component.IsLocked))
        {
            return;
        }

        CaptureEditSnapshot();
        // 多选删除只创建一个撤销快照，使用户可以一次恢复整批组件。
        foreach (ReportComponent component in _selectedComponents.Where(component => !component.IsLocked).ToArray())
        {
            GetOwnerComponents(component)?.Remove(component);
            _selectedComponents.Remove(component);
        }
        SelectedComponent = _selectedComponents.LastOrDefault();
        MarkChanged();
    }

    /// <summary>
    /// 移动组件而不改变尺寸；普通组件限制在报表带内，启用横向分页的顶层表允许右侧跨纸面但保持左边可见。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="left">左侧位置，单位为毫米。</param>
    /// <param name="top">顶部位置，单位为毫米。</param>
    public void MoveComponent(ReportComponent component, double left, double top)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.IsLocked) return;

        CaptureEditSnapshot();
        if (ApplyComponentMoveGroup([component], component, FindOwningContainer(component), left, top)) MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 调整组件尺寸，并限制最小宽高和当前报表带范围。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="width">宽度，单位为毫米。</param>
    /// <param name="height">高度，单位为毫米。</param>
    public void ResizeComponent(ReportComponent component, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.IsLocked) return;

        CaptureEditSnapshot();
        ApplyComponentBounds(component, component.Left, component.Top, width, height);
        MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 更新组件位置和尺寸。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="left">左侧位置，单位为毫米。</param>
    /// <param name="top">顶部位置，单位为毫米。</param>
    /// <param name="width">宽度，单位为毫米。</param>
    /// <param name="height">高度，单位为毫米。</param>
    public void UpdateComponentBounds(ReportComponent component, double left, double top, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.IsLocked) return;

        CaptureEditSnapshot();
        ApplyComponentBounds(component, left, top, width, height);
        MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 在画布拖动或缩放过程中实时更新组件边界，不额外捕获撤销快照。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="left">左侧位置，单位为毫米。</param>
    /// <param name="top">顶部位置，单位为毫米。</param>
    /// <param name="width">宽度，单位为毫米。</param>
    /// <param name="height">高度，单位为毫米。</param>
    public void PreviewComponentBounds(ReportComponent component, double left, double top, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.IsLocked) return;

        // 吸附只放在画布预览入口，属性面板输入仍可保留精确的小数值。
        if (IsGridSnapEnabled)
        {
            left = SnapToGrid(left);
            top = SnapToGrid(top);
            width = SnapToGrid(width);
            height = SnapToGrid(height);
        }
        ApplyComponentBounds(component, left, top, width, height);
        MarkChanged(geometryOnly: true);
    }

    /// <summary>提交属性栏的精确带高。无效值保留原高度并提示原因，不写入撤销历史。</summary>
    /// <param name="height">用户确认的毫米高度，不经过网格吸附。</param>
    internal void UpdateSelectedBandHeight(double height)
    {
        if (SelectedBand is not { } band) return;
        if (ReportTemplateValidator.GetBandHeightError(band, height) is string error)
        {
            SetError(error);
            return;
        }
        if (band.Height == height) return;
        CaptureEditSnapshot();
        band.Height = height;
        MarkChanged(geometryOnly: true);
    }

    /// <summary>
    /// 在拖动 Band 下边界时实时更新高度，不重复创建撤销快照。
    /// </summary>
    /// <param name="band">目标 Band。</param>
    /// <param name="height">新高度，单位为毫米。</param>
    public void PreviewBandHeight(ReportBand band, double height)
    {
        ArgumentNullException.ThrowIfNull(band);
        if (!double.IsFinite(height) || height < 0) return;
        // 仅明确拖到零位时允许折叠骨架带，正值的网格吸附及最小拖动高度仍按原规则。
        double normalizedHeight = height == 0 && ReportTemplateValidator.GetBandHeightError(band, height) is null
            ? 0 : Math.Max(4, IsGridSnapEnabled ? SnapToGrid(height) : Math.Round(height, 2, MidpointRounding.AwayFromZero));
        if (!double.IsFinite(normalizedHeight) || band.Height == normalizedHeight) return;
        band.Height = normalizedHeight;
        MarkChanged(geometryOnly: true);
    }
    /// <summary>
    /// 更新报表级 C# 脚本代码。
    /// </summary>
    /// <param name="code">脚本代码。</param>
    public void UpdateReportScriptCode(string code)
    {
        CaptureEditSnapshot();
        Report.ScriptCode = code;
        MarkChanged();
    }

    /// <summary>
    /// 设置组件事件脚本代码。代码为空时移除对应事件绑定。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="eventName">事件名称。</param>
    /// <param name="code">脚本代码。</param>
    public void UpdateComponentScriptEvent(ReportComponent component, string eventName, string code)
    {
        ArgumentNullException.ThrowIfNull(component);

        if (string.IsNullOrWhiteSpace(eventName))
        {
            SetError("脚本事件名称不能为空。");
            return;
        }

        CaptureEditSnapshot();
        ReportScriptEventBinding? binding = component.ScriptEvents.FirstOrDefault(item => string.Equals(item.EventName, eventName, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(code))
        {
            if (binding is not null)
            {
                component.ScriptEvents.Remove(binding);
            }
        }
        else if (binding is null)
        {
            component.ScriptEvents.Add(new ReportScriptEventBinding
            {
                EventName = eventName.Trim(),
                Code = code,
            });
        }
        else
        {
            binding.Code = code;
        }

        MarkChanged();
    }

    /// <summary>
    /// 获取组件指定事件的脚本代码。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="eventName">事件名称。</param>
    /// <returns>脚本代码；未绑定时返回空字符串。</returns>
    public static string GetComponentScriptEventCode(ReportComponent component, string eventName)
    {
        ArgumentNullException.ThrowIfNull(component);
        return component.ScriptEvents.FirstOrDefault(item => string.Equals(item.EventName, eventName, StringComparison.OrdinalIgnoreCase))?.Code ?? string.Empty;
    }

    /// <summary>
    /// 向表格末尾添加一行。
    /// </summary>
    /// <param name="table">目标表格。</param>
    public void AddTableRow(TableObject table)
    {
        InsertTableRow(table, table.Rows.Count);
    }

    /// <summary>在指定索引插入表格行，并继承相邻行的行高和单元格格式。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="rowIndex">插入位置，范围会收敛到 0 到当前行数。</param>
    public void InsertTableRow(TableObject table, int rowIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        int normalizedIndex = Math.Clamp(rowIndex, 0, table.Rows.Count);
        TableRow? template = table.Rows.Count == 0 ? null : table.Rows[Math.Min(normalizedIndex, table.Rows.Count - 1)];
        double newRowHeight = template?.Height ?? 8;
        if (!TryGetTableRowsHeight(table.Rows.Select(row => row.Height).Append(newRowHeight), out double totalHeight)) return;
        CaptureEditSnapshot();
        int preferredColumn = ReferenceEquals(SelectedComponent, table)
            ? Math.Max(0, SelectedTableColumnIndex)
            : 0;
        int columnCount = Math.Max(1, GetTableColumnCount(table));
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCellPlacement[] crossing = placements.Where(item => item.Row < normalizedIndex && item.Row + item.RowSpan > normalizedIndex).ToArray();
        foreach (TableCellPlacement item in crossing) item.Cell.RowSpan++;
        TableRow created = new()
        {
            Height = newRowHeight,
            AutoSize = template?.AutoSize ?? false,
            MinHeight = template?.MinHeight ?? 0,
            MaxHeight = template?.MaxHeight,
            Cells = Enumerable.Range(0, columnCount).Where(column => !crossing.Any(item => column >= item.Column && column < item.Column + item.ColumnSpan))
                .Select(column => CreateTableCellLike(FindTableCellAt(placements, Math.Min(normalizedIndex, Math.Max(0, table.Rows.Count - 1)), column)))
                .ToList(),
        };
        table.Rows.Insert(normalizedIndex, created);
        // 行结构编辑忠实反映实际总高，不把其他行压缩进旧外框，也不移动表格位置。
        table.Height = totalHeight;
        SelectTableCellAtLogicalCoordinate(table, normalizedIndex, preferredColumn);
        MarkChanged();
    }

    /// <summary>
    /// 删除表格中的指定行。至少保留一行，避免表格失去可编辑结构。
    /// </summary>
    /// <param name="table">目标表格。</param>
    /// <param name="row">待删除行。</param>
    public void RemoveTableRow(TableObject table, TableRow row)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(row);

        if (table.Rows.Count <= 1)
        {
            return;
        }

        int removedIndex = table.Rows.IndexOf(row);
        if (removedIndex < 0) return;
        if (!TryGetTableRowsHeight(table.Rows.Where((_, index) => index != removedIndex).Select(item => item.Height), out double totalHeight)) return;
        int selectedColumn = SelectedTableColumnIndex;
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCellPlacement[] startsInRemovedRow = placements.Where(item => item.Row == removedIndex).ToArray();
        TableCellPlacement[] crossesRemovedRow = placements.Where(item => item.Row < removedIndex && item.Row + item.RowSpan > removedIndex).ToArray();
        CaptureEditSnapshot();
        foreach (TableCellPlacement item in crossesRemovedRow) item.Cell.RowSpan = Math.Max(1, item.Cell.RowSpan - 1);
        List<TableCellPlacement> moved = startsInRemovedRow.Where(item => item.RowSpan > 1).ToList();
        foreach (TableCellPlacement item in moved) item.Cell.RowSpan--;
        table.Rows.Remove(row);
        table.Height = totalHeight;
        if (moved.Count > 0 && removedIndex < table.Rows.Count)
        {
            TableRow replacement = table.Rows[removedIndex];
            Dictionary<TableCell, int> columns = placements.Where(item => replacement.Cells.Contains(item.Cell)).ToDictionary(item => item.Cell, item => item.Column);
            foreach (TableCellPlacement item in moved)
            {
                replacement.CoveredCells.RemoveAll(covered => covered.Column == item.Column);
                replacement.Cells.Add(item.Cell);
                columns[item.Cell] = item.Column;
            }
            replacement.Cells.Sort((left, right) => columns[left].CompareTo(columns[right]));
        }
        SelectTableCellAtLogicalCoordinate(table, Math.Clamp(removedIndex, 0, table.Rows.Count - 1), Math.Max(0, selectedColumn));
        MarkChanged();
    }

    /// <summary>
    /// 向表格末尾添加一列。
    /// </summary>
    /// <param name="table">目标表格。</param>
    public void AddTableColumn(TableObject table)
    {
        InsertTableColumn(table, GetTableColumnCount(table));
    }

    /// <summary>在指定索引插入表格列，并继承相邻列的单元格格式。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="columnIndex">插入位置，范围会收敛到现有列边界。</param>
    public void InsertTableColumn(TableObject table, int columnIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        CaptureEditSnapshot();
        int preferredRow = ReferenceEquals(SelectedComponent, table)
            ? Math.Max(0, SelectedTableRowIndex)
            : 0;
        if (table.Rows.Count == 0)
        {
            TableRow createdRow = new() { Cells = [new TableCell()] };
            table.Rows.Add(createdRow); table.Height = createdRow.Height;
        }
        int existingColumns = Math.Max(1, GetTableColumnCount(table));
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        EnsureTableColumns(table, existingColumns);
        int normalizedIndex = Math.Clamp(columnIndex, 0, existingColumns);
        // 覆盖格按物理列存储，列结构变化必须与可见格一起平移，否则拆分/FRX回写会错列。
        foreach (TableCoveredCell covered in table.Rows.SelectMany(row => row.CoveredCells))
            if (covered.Column >= normalizedIndex) covered.Column++;
        TableColumn? templateColumn = table.Columns.Count == 0 ? null : table.Columns[Math.Min(normalizedIndex, table.Columns.Count - 1)];
        table.Columns.Insert(normalizedIndex, new TableColumn
        {
            Name = $"Column{table.Columns.Count + 1}",
            Width = templateColumn?.Width is > 0 ? templateColumn.Width : table.Width / Math.Max(1, existingColumns),
            AutoSize = templateColumn?.AutoSize ?? false,
            MinWidth = templateColumn?.MinWidth ?? 0,
            MaxWidth = templateColumn?.MaxWidth,
        });
        NormalizeTableColumnWidths(table);
        TableCell? firstCreated = null;
        TableCell? preferredCreated = null;
        TableCellPlacement[] crossing = placements.Where(item => item.Column < normalizedIndex && item.Column + item.ColumnSpan > normalizedIndex).ToArray();
        foreach (TableCellPlacement item in crossing) item.Cell.ColumnSpan++;
        Dictionary<TableCell, int> logicalColumns = placements.ToDictionary(item => item.Cell, item => item.Column >= normalizedIndex ? item.Column + 1 : item.Column);
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TableRow row = table.Rows[rowIndex];
            if (crossing.Any(item => rowIndex >= item.Row && rowIndex < item.Row + item.RowSpan)) continue;
            int sourceColumnIndex = Math.Clamp(normalizedIndex, 0, existingColumns - 1);
            TableCell created = CreateTableCellLike(FindTableCellAt(placements, rowIndex, sourceColumnIndex), rowIndex == 0 ? $"列 {normalizedIndex + 1}" : string.Empty);
            logicalColumns[created] = normalizedIndex;
            row.Cells.Add(created);
            row.Cells.Sort((left, right) => logicalColumns[left].CompareTo(logicalColumns[right]));
            firstCreated ??= created;
            if (rowIndex == Math.Clamp(preferredRow, 0, table.Rows.Count - 1)) preferredCreated = created;
        }
        if ((preferredCreated ?? firstCreated) is TableCell selectedCell) SelectInsertedTableCell(table, selectedCell);
        else SelectTableCellAtLogicalCoordinate(table, preferredRow, normalizedIndex);
        MarkChanged();
    }

    /// <summary>
    /// 删除表格中的指定列。至少保留一列，避免表格失去可编辑结构。
    /// </summary>
    /// <param name="table">目标表格。</param>
    /// <param name="columnIndex">列索引。</param>
    public void RemoveTableColumn(TableObject table, int columnIndex)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (columnIndex < 0 || GetTableColumnCount(table) <= 1)
        {
            return;
        }

        int selectedRow = SelectedTableRowIndex;
        CaptureEditSnapshot();

        int columnCount = GetTableColumnCount(table);
        EnsureTableColumns(table, columnCount);
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        foreach (TableCellPlacement item in placements.Where(item => columnIndex >= item.Column && columnIndex < item.Column + item.ColumnSpan))
        {
            if (item.ColumnSpan > 1) item.Cell.ColumnSpan--;
            else table.Rows[item.OwnerRow].Cells.Remove(item.Cell);
        }
        foreach (TableRow row in table.Rows)
        {
            row.CoveredCells.RemoveAll(covered => covered.Column == columnIndex);
            foreach (TableCoveredCell covered in row.CoveredCells)
                if (covered.Column > columnIndex) covered.Column--;
        }
        if (columnIndex < table.Columns.Count) table.Columns.RemoveAt(columnIndex);
        NormalizeTableColumnWidths(table);
        SelectTableCellAtLogicalCoordinate(table, Math.Max(0, selectedRow), Math.Min(columnIndex, columnCount - 2));
        MarkChanged();
    }

    /// <summary>
    /// 按指定控制柄预览组件缩放，保持控制柄对侧边缘不动，并限制在直接父容器或 Band 内。
    /// </summary>
    /// <param name="component">目标组件。</param>
    /// <param name="startLeft">操作开始时的左坐标，单位为毫米。</param>
    /// <param name="startTop">操作开始时的顶坐标，单位为毫米。</param>
    /// <param name="startWidth">操作开始时的宽度，单位为毫米。</param>
    /// <param name="startHeight">操作开始时的高度，单位为毫米。</param>
    /// <param name="horizontalDelta">指针水平位移，单位为毫米。</param>
    /// <param name="verticalDelta">指针垂直位移，单位为毫米。</param>
    /// <param name="handle">正在拖动的边或角。</param>
    public void PreviewComponentResize(
        ReportComponent component,
        double startLeft,
        double startTop,
        double startWidth,
        double startHeight,
        double horizontalDelta,
        double verticalDelta,
        ComponentResizeHandle handle)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.IsLocked) return;

        const double minWidth = 5;
        const double minHeight = 4;
        ContainerObject? ownerContainer = FindOwningContainer(component);
        double ownerWidth = ownerContainer?.Width ?? SelectedPage?.Settings.Width ?? 210;
        double ownerHeight = ownerContainer?.Height ?? SelectedBand?.Height ?? Math.Max(startTop + startHeight, minHeight);
        if (component is LineObject line)
        {
            ResizeLine(line, new(startLeft, startTop, startWidth, startHeight),
                (horizontalDelta, verticalDelta, ownerWidth, ownerHeight), handle);
            MarkChanged(geometryOnly: true);
            return;
        }
        bool horizontalOverflow = SupportsHorizontalDesignOverflow(component, ownerContainer);
        double left = startLeft;
        double top = startTop;
        double right = startLeft + startWidth;
        double bottom = startTop + startHeight;

        bool movesLeft = handle is ComponentResizeHandle.TopLeft or ComponentResizeHandle.Left or ComponentResizeHandle.BottomLeft;
        bool movesRight = handle is ComponentResizeHandle.TopRight or ComponentResizeHandle.Right or ComponentResizeHandle.BottomRight;
        bool movesTop = handle is ComponentResizeHandle.TopLeft or ComponentResizeHandle.Top or ComponentResizeHandle.TopRight;
        bool movesBottom = handle is ComponentResizeHandle.BottomLeft or ComponentResizeHandle.Bottom or ComponentResizeHandle.BottomRight;

        if (movesLeft)
        {
            double requested = startLeft + horizontalDelta;
            left = IsGridSnapEnabled ? SnapToGrid(requested) : requested;
            double maximumLeft = horizontalOverflow ? Math.Min(right - minWidth, ownerWidth - minWidth) : right - minWidth;
            left = Math.Clamp(left, 0, Math.Max(0, maximumLeft));
        }
        else if (movesRight)
        {
            double requested = right + horizontalDelta;
            right = IsGridSnapEnabled ? SnapToGrid(requested) : requested;
            double maximumRight = horizontalOverflow ? double.MaxValue : ownerWidth;
            right = Math.Clamp(right, Math.Min(maximumRight, left + minWidth), maximumRight);
        }

        if (movesTop)
        {
            double requested = startTop + verticalDelta;
            top = IsGridSnapEnabled ? SnapToGrid(requested) : requested;
            top = Math.Clamp(top, 0, Math.Max(0, bottom - minHeight));
        }
        else if (movesBottom)
        {
            double requested = bottom + verticalDelta;
            bottom = IsGridSnapEnabled ? SnapToGrid(requested) : requested;
            bottom = Math.Clamp(bottom, Math.Min(ownerHeight, top + minHeight), ownerHeight);
        }

        ApplyComponentBounds(component, left, top, right - left, bottom - top);
        MarkChanged(geometryOnly: true);
    }

    /// <summary>调整指定表格列宽，并在保持表格总宽不变的前提下按比例分配其他列。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="columnIndex">零基列索引。</param>
    /// <param name="width">目标列宽，单位为毫米。</param>
    public void UpdateTableColumnWidth(TableObject table, int columnIndex, double width)
    {
        ArgumentNullException.ThrowIfNull(table);
        int columnCount = GetTableColumnCount(table);
        if (columnIndex < 0 || columnIndex >= columnCount || !double.IsFinite(width)) return;
        EnsureTableColumns(table, columnCount);
        const double minimumWidth = 2;
        double totalWidth = Math.Max(minimumWidth * columnCount, table.Width);
        double targetWidth = columnCount == 1
            ? totalWidth
            : Math.Clamp(width, minimumWidth, totalWidth - minimumWidth * (columnCount - 1));
        if (Math.Abs(table.Columns[columnIndex].Width - targetWidth) < 0.0001) return;

        CaptureEditSnapshot();
        double otherCurrent = table.Columns.Where((_, index) => index != columnIndex).Sum(column => Math.Max(minimumWidth, column.Width));
        double otherTarget = totalWidth - targetWidth;
        for (int index = 0; index < table.Columns.Count; index++)
        {
            if (index == columnIndex) table.Columns[index].Width = targetWidth;
            else table.Columns[index].Width = otherCurrent > 0
                ? Math.Max(minimumWidth, Math.Max(minimumWidth, table.Columns[index].Width) / otherCurrent * otherTarget)
                : otherTarget / Math.Max(1, columnCount - 1);
        }
        NormalizeTableColumnWidths(table);
        MarkChanged();
    }

    /// <summary>在拖动列分隔线时实时调整相邻两列，保持表格总宽和其他列宽不变。</summary>
    /// <param name="table">目标表格。</param>
    /// <param name="leftColumnIndex">分隔线左侧列索引。</param>
    /// <param name="startLeftWidth">拖动开始时左列宽度，单位为毫米。</param>
    /// <param name="startRightWidth">拖动开始时右列宽度，单位为毫米。</param>
    /// <param name="delta">指针相对起点的水平毫米增量。</param>
    public void PreviewTableColumnBoundary(TableObject table, int leftColumnIndex, double startLeftWidth, double startRightWidth, double delta)
    {
        ArgumentNullException.ThrowIfNull(table);
        int columnCount = GetTableColumnCount(table);
        if (leftColumnIndex < 0 || leftColumnIndex + 1 >= columnCount || !double.IsFinite(delta)) return;
        EnsureTableColumns(table, columnCount);
        const double minimumWidth = 2;
        double combined = Math.Max(minimumWidth * 2, startLeftWidth + startRightWidth);
        double left = Math.Clamp(startLeftWidth + delta, minimumWidth, combined - minimumWidth);
        table.Columns[leftColumnIndex].Width = left;
        table.Columns[leftColumnIndex + 1].Width = combined - left;
        NotifyGeometryChanged();
    }

    /// <summary>提交一次列分隔线拖动，把预览结果标记为已修改状态。</summary>
    public void CommitTableColumnResize()
    {
        MarkChanged(geometryOnly: true);
    }

    /// <summary>创建只继承格式、不复制正文和跨度的单元格，供行列插入复用。</summary>
    private static TableCell CreateTableCellLike(TableCell? template, string text = "") => new()
    {
        Text = text,
        FontFamily = template?.FontFamily,
        Foreground = template?.Foreground,
        Background = template?.Background,
        FontSize = template?.FontSize,
        Bold = template?.Bold,
        Italic = template?.Italic,
        FormatString = template?.FormatString,
        HorizontalAlignment = template?.HorizontalAlignment ?? TextHorizontalAlignment.Left,
        VerticalAlignment = template?.VerticalAlignment ?? TextVerticalAlignment.Top,
        BorderLines = template?.BorderLines,
        BorderColor = template?.BorderColor,
        BorderWidth = template?.BorderWidth,
        BorderStyle = template?.BorderStyle,
        BorderSides = template?.BorderSides?.Clone(),
    };

    /// <summary>为旧模板补齐列定义；几何编辑默认归一宽度，纯分页属性编辑可保留原宽度声明。</summary>
    private static void EnsureTableColumns(TableObject table, int columnCount, bool normalizeWidths = true)
    {
        if (columnCount <= 0) return;
        double fallback = table.Columns.Where(column => column.Width > 0 && double.IsFinite(column.Width)).Select(column => column.Width).DefaultIfEmpty(table.Width / columnCount).Average();
        while (table.Columns.Count < columnCount)
        {
            table.Columns.Add(new TableColumn { Name = $"Column{table.Columns.Count + 1}", Width = fallback });
        }
        if (table.Columns.Count > columnCount) table.Columns.RemoveRange(columnCount, table.Columns.Count - columnCount);
        if (normalizeWidths) NormalizeTableColumnWidths(table);
    }

    /// <summary>把列宽按比例归一到组件总宽，避免连续插删和旧模板产生累计误差。</summary>
    private static void NormalizeTableColumnWidths(TableObject table)
    {
        if (table.Columns.Count == 0) return;
        double fallback = Math.Max(2, table.Width / table.Columns.Count);
        double[] weights = table.Columns.Select(column => column.Width > 0 && double.IsFinite(column.Width) ? column.Width : fallback).ToArray();
        double target = Math.Max(table.Columns.Count * 2, table.Width);
        double scale = target / weights.Sum();
        for (int index = 0; index < table.Columns.Count; index++) table.Columns[index].Width = weights[index] * scale;
    }

    /// <summary>把新建单元格设为当前属性编辑目标，不额外触发中间状态通知。</summary>
    private void SelectInsertedTableCell(TableObject table, TableCell cell)
    {
        SelectedComponent = table;
        ResetComponentSelection(table);
        _selectedTableCell = cell;
        _selectedTableCellAnchor = cell;
    }

    /// <summary>查找覆盖指定逻辑坐标的单元格，供复杂表头插删时继承格式。</summary>
    private static TableCell? FindTableCellAt(IEnumerable<TableCellPlacement> placements, int row, int column)
    {
        return placements.FirstOrDefault(item => row >= item.Row && row < item.Row + item.RowSpan && column >= item.Column && column < item.Column + item.ColumnSpan)?.Cell;
    }

    /// <summary>把结构编辑后的焦点收敛到最接近指定逻辑坐标的可见单元格。</summary>
    private void SelectTableCellAtLogicalCoordinate(TableObject table, int row, int column)
    {
        List<TableCellPlacement> placements = BuildTableCellPlacements(table);
        TableCellPlacement? target = placements.FirstOrDefault(item => row >= item.Row && row < item.Row + item.RowSpan && column >= item.Column && column < item.Column + item.ColumnSpan)
            ?? placements.OrderBy(item => Math.Abs(item.Row - row) + Math.Abs(item.Column - column)).FirstOrDefault();
        if (target is null)
        {
            _selectedTableCell = null;
            _selectedTableCellAnchor = null;
            return;
        }
        SelectedComponent = table;
        ResetComponentSelection(table);
        _selectedTableCell = target.Cell;
        _selectedTableCellAnchor = target.Cell;
    }

    /// <summary>
    /// 更新表格行高。
    /// </summary>
    /// <param name="row">目标行。</param>
    /// <param name="height">行高，单位为毫米。</param>
    public void UpdateTableRowHeight(TableRow row, double height)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!TryGetTableRowsHeight([height], out _)) return;
        var owners = EnumerateComponents(Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components))
            .OfType<TableObject>().Where(table => table.Rows.Contains(row)).Distinct().ToArray();
        List<(TableObject Table, double Height)> bounds = [];
        foreach (var table in owners)
        {
            if (!TryGetTableRowsHeight(table.Rows.Select(item => ReferenceEquals(item, row) ? height : item.Height), out double totalHeight)) return;
            bounds.Add((table, totalHeight));
        }
        CaptureEditSnapshot();
        row.Height = height;
        foreach (var bound in bounds) bound.Table.Height = bound.Height;
        MarkChanged();
    }

    /// <summary>
    /// 更新表格单元格文本。
    /// </summary>
    /// <param name="cell">目标单元格。</param>
    /// <param name="text">文本内容。</param>
    public void UpdateTableCellText(TableCell cell, string text)
    {
        ArgumentNullException.ThrowIfNull(cell);
        CaptureEditSnapshot();
        cell.Text = text;
        MarkChanged();
    }

    /// <summary>
    /// 更新表格单元格表达式。
    /// </summary>
    /// <param name="cell">目标单元格。</param>
    /// <param name="expression">表达式内容。为空时使用单元格文本。</param>
    public void UpdateTableCellExpression(TableCell cell, string? expression)
    {
        ArgumentNullException.ThrowIfNull(cell);
        CaptureEditSnapshot();
        cell.Expression = string.IsNullOrWhiteSpace(expression) ? null : expression;
        MarkChanged();
    }

    /// <summary>更新指定表格单元格的格式或结构属性，并创建一次撤销快照。</summary>
    /// <param name="table">拥有该单元格的表格。</param>
    /// <param name="cell">目标单元格。</param>
    /// <param name="update">需要执行的单元格修改。</param>
    public void UpdateTableCell(TableObject table, TableCell cell, Action<TableCell> update)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(cell);
        ArgumentNullException.ThrowIfNull(update);
        if (!table.Rows.Any(row => row.Cells.Contains(cell))) return;
        CaptureEditSnapshot();
        update(cell);
        SelectedComponent = table;
        if (!_selectedComponents.Contains(table)) ResetComponentSelection(table);
        _selectedTableCell = cell;
        _selectedTableCellAnchor = cell;
        MarkChanged();
    }

    /// <summary>
    /// 通知设计器状态已变更。
    /// </summary>
    public void NotifyChanged()
    {
        _pendingPointerGeometry = false;
        // 文件命令的结果只保留到下一次操作。若新操作已有自己的提示，继续显示新提示。
        if (_lastFileStatus is not null && StatusMessage == _lastFileStatus) StatusMessage = null;
        _lastFileStatus = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// 标记当前模板已有未保存修改。
    /// </summary>
    public void MarkChanged() => MarkChanged(geometryOnly: false);

    /// <summary>使导出和校验结果失效，设置未保存标记并通知工作区。连续拖动期间复用脚本分析。</summary>
    /// <param name="geometryOnly">仅位置、宽高变化时为真。跨带、改名、事件或内容变化都必须重新分析脚本。</param>
    private void MarkChanged(bool geometryOnly)
    {
        InvalidateGeneratedFiles();
        if (!geometryOnly) CheckSqlTrialsAfterEdit();
        InvalidateValidationIssues();
        if (!geometryOnly) InvalidateScriptAnalysis();
        HasUnsavedChanges = true;
        ErrorMessage = null;
        if (geometryOnly) NotifyGeometryChanged();
        else NotifyChanged();
    }

    /// <summary>
    /// 在即将修改报表前捕获撤销快照。
    /// </summary>
    public void CaptureEditSnapshot()
    {
        CaptureUndoSnapshot();
    }

    private void AddComponent(ReportComponent component, ContainerObject? ownerContainer = null, bool useSelectionContainer = true, ReportDataSource? fieldSource = null)
    {
        if (SelectedBand is null)
        {
            return;
        }

        // Ribbon/字段单击新增沿用当前容器上下文；显式 Band 放置会先 SelectBand 清理组件选择，因此仍进入顶层。
        if (useSelectionContainer)
        {
            ownerContainer ??= SelectedComponent as ContainerObject
                ?? (SelectedComponent is null ? null : FindOwningContainer(SelectedComponent));
        }
        CaptureEditSnapshot();
        // 字段创建与首次数据带绑定共享同一快照，撤销不能只删组件却遗留隐式绑定。
        if (fieldSource is not null && SelectedBand.Kind == ReportBandKind.Data && string.IsNullOrWhiteSpace(SelectedBand.DataSourceName))
            SelectedBand.DataSourceName = fieldSource.Name;
        if (ownerContainer is not null) ownerContainer.Components.Add(component);
        if (ownerContainer is not null && component is not LineObject) FitNewComponentToContainer(component, ownerContainer);
        // Ribbon 点击添加与工具箱拖放必须共享边界约束，避免默认大尺寸组件溢出较矮的 Band。
        ApplyComponentBounds(component, component.Left, component.Top, component.Width, component.Height, placingField: fieldSource is not null);
        if (ownerContainer is null) SelectedBand.Components.Add(component);
        SelectedComponent = component;
        ResetComponentSelection(component);
        MarkChanged();
    }

    /// <summary>优先保留新组件的放置点，并把默认尺寸收敛到容器剩余区域。</summary>
    private static void FitNewComponentToContainer(ReportComponent component, ContainerObject owner)
    {
        const double minWidth = 5;
        const double minHeight = 4;
        component.Left = Math.Clamp(component.Left, 0, Math.Max(0, owner.Width - minWidth));
        component.Top = Math.Clamp(component.Top, 0, Math.Max(0, owner.Height - minHeight));
        component.Width = Math.Min(component.Width, Math.Max(minWidth, owner.Width - component.Left));
        double height = Math.Min(component.Height, Math.Max(minHeight, owner.Height - component.Top));
        if (component is TableObject table && Math.Abs(height - component.Height) > .000001) RescaleTableRows(table, height);
        component.Height = height;
    }

    private void ApplyComponentBounds(ReportComponent component, double left, double top, double width, double height, bool placingField = false)
    {
        double minWidth = 5;
        double minHeight = 4;
        ContainerObject? ownerContainer = FindOwningContainer(component);
        double pageWidth = ownerContainer?.Width ?? SelectedPage?.Settings.Width ?? 210;
        double bandHeight = ownerContainer?.Height ?? SelectedBand?.Height ?? Math.Max(top + height, minHeight);
        // 字段坐标以内容区为原点，保留吸附后的落点，靠近右边距时只缩短新文本框。
        if (placingField && ownerContainer is null && SelectedPage?.Settings is { } settings)
        {
            pageWidth = Math.Max(0, settings.Width - settings.LeftMargin - settings.RightMargin);
            if (pageWidth > 0) minWidth = Math.Min(minWidth, pageWidth);
            width = Math.Min(width, pageWidth - Math.Max(0, left));
        }
        if (component is LineObject line)
        {
            ApplyLineBounds(line, new(left, top, width, height), pageWidth, bandHeight);
            return;
        }
        bool wideTable = SupportsHorizontalDesignOverflow(component, ownerContainer);
        double effectiveWidth = Math.Clamp(width, minWidth, wideTable ? double.MaxValue : Math.Max(minWidth, pageWidth));
        double effectiveHeight = Math.Clamp(height, minHeight, Math.Max(minHeight, bandHeight));

        double maximumLeft = wideTable ? pageWidth - minWidth : pageWidth - effectiveWidth;
        component.Left = Math.Clamp(left, 0, Math.Max(0, maximumLeft));
        component.Top = Math.Clamp(top, 0, Math.Max(0, bandHeight - effectiveHeight));
        component.Width = effectiveWidth;
        if (component is TableObject table && Math.Abs(effectiveHeight - component.Height) > .000001) RescaleTableRows(table, effectiveHeight);
        component.Height = effectiveHeight;
    }

    private void LoadReport(ReportDocument report, string statusMessage, byte[] savePoint, ReportPreviewData? previewData)
    {
        IsScriptEditorOpen = false;
        FocusedScriptMethod = null;
        InvalidateValidationIssues(documentChanged: true);
        InvalidateScriptAnalysis();
        ResetPreviewData(false, true);
        Report = report;
        _savedReportJson = savePoint;
        if (previewData is not null) PublishPreviewData(report, previewData);
        ImportDiagnostics = [];
        SelectedPage = Report.Pages.FirstOrDefault();
        SelectedBand = SelectedPage?.Bands.FirstOrDefault();
        SelectedComponent = null;
        HasUnsavedChanges = false;
        ErrorMessage = null;
        StatusMessage = statusMessage;
        ResetComponentSelection();
        NotifyChanged();
    }

    private void SetError(string message)
    {
        ErrorMessage = message;
        StatusMessage = null;
        NotifyChanged();
    }

    private async Task<RenderContext> CreateRenderContextAsync(RenderFormat format, bool layoutOnly = false,
        IReadOnlyDictionary<string, string>? inputs = null)
    {
        ClearRuntimeExpressionIssues();
        ReportDocument owner = Report;
        int version = _previewDataVersion;
        if (_textMeasurer is IReportTextMeasurerPreparation preparation)
            await preparation.PrepareAsync(owner);
        EnsurePreviewDataVersion(version);
        if (!ReferenceEquals(owner, Report)) throw new ReportDataSourceException("报告已切换，请重新生成预览。");
        ReportExecutionContext executionContext = await ResolvePreviewDataAsync(owner, layoutOnly).ConfigureAwait(false);
        // 精简版 WebAssembly ICU 不一定包含拼音排序表。只将文字比较交给当前浏览器，数据仍在本机。
        if (_browserRuntime is Microsoft.JSInterop.IJSInProcessRuntime local)
            executionContext.BandTextComparison = (a, b) => local.Invoke<int>("artsReportText.compare", [a, b]);
        if (_matrixDetailView is not null) owner = _matrixDetailView;
        if (format != RenderFormat.Html) inputs ??= _currentPreviewInputs;
        foreach (var choice in _expandedDetails)
            executionContext.Parameters.Set(choice.Key + ".ExpandedKeys", choice.Value);
        foreach (var pair in _matrixDetailParameters) executionContext.Parameters.Set(pair.Key, pair.Value);
        if (inputs is not null)
            foreach (var input in owner.Dialogs.SelectMany(dialog => dialog.Controls))
                if (input.InputPath() is { } path && inputs.TryGetValue(path, out string? value))
                    executionContext.Parameters.Set(path, value);
        EnsurePreviewDataVersion(version);
        ReportComponent? failedComponent = null;
        bool hasOwnedConditionLayoutFailure = false;
        (ReportComponent Component, int Ordinal)? failedComponentCondition = null;
        TableCell? failedCell = null;
        (TextObject Text, int Ordinal, int Character)? failedFragment = null;
        (TableObject Table, TableCell Cell, int Ordinal, int Character)? failedCellFragment = null;
        (TableObject Table, TableCell Cell, int Ordinal)? failedCellCondition = null;
        (MatrixObject Matrix, string Property)? failedMatrixExpression = null;
        (MatrixObject Matrix, string Property, int Ordinal, int Character)? failedMatrixCorner = null;
        (ChartObject Chart, string Property)? failedChartExpression = null;
        (RichTextObject Rich, int Ordinal, int Character)? failedRichFragment = null;
        ReportLayoutDocument layoutDocument;
        try
        {
            // 与基础准备入口一致，只识别完整的只读声明。浏览器不加载脚本程序集或解析本地文件路径。
            var bandRules = NativePageBandRules.Create(owner, executionContext);
            var pageNumbers = _hostPageNumbers ?? (_openedFrx ? new NativePageNumberFormats() : null);
            Func<int, int?, string>? pageFormatter = pageNumbers is null ? null : pageNumbers.Format;
            layoutDocument = await _layoutEngine.LayoutAsync(owner, new ReportLayoutOptions
            {
                Continuation = Continuation,
                AutoCalculateTotalPages = pageFormatter is null,
                UseLegacyTextLayout = pageFormatter is not null,
                PremeasureParagraphs = true,
                EncodeBarcodeImage = format == RenderFormat.Html ? EncodeBrowserBarcode : null,
                PreserveEmptyTextHeight = layoutOnly,
                ResolveDisplayValue = CreatePreviewDisplayRules(owner, executionContext, layoutOnly),
                MatrixPreview = format == RenderFormat.Html ? _matrixPreview.BeginRender() : null,
                ResolveRowAppearance = NativeRowAppearanceRules.Create(owner),
                ResolveRightToLeft = NativeRowDirectionRules.Create(owner),
                PageChildVisibility = bandRules?.Visibility,
                RecordBreakIntervals = bandRules?.PageSizes,
                TextMeasurer = _textMeasurer,
                ExecutionContext = executionContext,
                EvaluateExpression = (expression, context) => _expressionEvaluator.Evaluate(expression,
                    new ExpressionEvaluationOptions { ExecutionContext = context, FormatPageNumber = pageFormatter }),
                ResolveSubreport = owner.ResolveSubreport,
                RichTextExpressionFailure = (rich, position, error) =>
                {
                    if (failedRichFragment is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, rich))
                        failedRichFragment = (rich, position.Ordinal, position.Character);
                },
                MatrixExpressionFailure = (matrix, property, error) =>
                {
                    bool conditionFailure = error is ReportLayoutException && property.EndsWith("/Condition", StringComparison.Ordinal);
                    if (failedMatrixExpression is null && (error is ReportExpressionException || conditionFailure) && ContainsRuntimeComponent(owner, matrix))
                    {
                        failedMatrixExpression = (matrix, property);
                        if (conditionFailure) { failedComponent ??= matrix; hasOwnedConditionLayoutFailure = true; }
                    }
                },
                MatrixCornerExpressionFailure = (matrix, property, position, error) =>
                {
                    if (failedMatrixCorner is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, matrix))
                        failedMatrixCorner = (matrix, property, position.Ordinal, position.Character);
                },
                ChartExpressionFailure = (chart, property, error) =>
                {
                    if (failedChartExpression is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, chart))
                        failedChartExpression = (chart, property);
                },
                ComponentFailure = (component, error) =>
                {
                    if (failedComponent is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, component)) failedComponent = component;
                },
                ComponentConditionFailure = (component, ordinal, error) =>
                {
                    if (failedComponentCondition is null && error is (ReportExpressionException or ReportLayoutException) && ContainsRuntimeComponent(owner, component))
                    {
                        failedComponentCondition = (component, ordinal);
                        if (error is ReportLayoutException) { failedComponent ??= component; hasOwnedConditionLayoutFailure = true; }
                    }
                },
                TableCellFailure = (table, cell, error) =>
                {
                    if (failedComponent is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, table)
                        && table.Rows.Any(row => row.Cells.Any(item => ReferenceEquals(item, cell))))
                    { failedComponent = table; failedCell = cell; }
                },
                TableCellExpressionFailure = (table, cell, position, error) =>
                {
                    // 原普通表物化入口给出归属，不能按共享Cell第一次出现的位置猜失败表。
                    if (failedCellFragment is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, table)
                        && table.Rows.Any(row => row.Cells.Any(item => ReferenceEquals(item, cell))))
                        failedCellFragment = (table, cell, position.Ordinal, position.Character);
                },
                TableCellConditionFailure = (table, cell, ordinal, error) =>
                {
                    if (failedCellCondition is null && error is (ReportExpressionException or ReportLayoutException) && ContainsRuntimeComponent(owner, table)
                        && table.Rows.Any(row => row.Cells.Any(item => ReferenceEquals(item, cell))))
                    {
                        failedCellCondition = (table, cell, ordinal);
                        if (error is ReportLayoutException)
                        {
                            if (failedComponent is null) { failedComponent = table; failedCell = cell; }
                            hasOwnedConditionLayoutFailure = true;
                        }
                    }
                },
                TextExpressionFailure = (text, ordinal, character, error) =>
                {
                    // 表格求值复用的临时Text不属于画布，不能把其字符位置贴到另一组件。
                    if (failedFragment is null && error is ReportExpressionException && ContainsRuntimeComponent(owner, text))
                        failedFragment = (text, ordinal, character);
                },
            }).ConfigureAwait(false);
        }
        // 只有被条件观察器确认来源的布局异常可复用规则导航，不能泛化捕获全部布局失败。
        catch (Exception error) when (error is ReportExpressionException || error is ReportLayoutException && hasOwnedConditionLayoutFailure)
        {
            EnsurePreviewDataVersion(version);
            if (failedComponent is not null)
            {
                (int Ordinal, int Character)? fragment = failedFragment is { } value && ReferenceEquals(value.Text, failedComponent)
                    ? (value.Ordinal, value.Character) : null;
                if (failedCellFragment is { } cellValue && ReferenceEquals(cellValue.Table, failedComponent) && ReferenceEquals(cellValue.Cell, failedCell))
                    fragment = (cellValue.Ordinal, cellValue.Character);
                if (failedRichFragment is { } richValue && ReferenceEquals(richValue.Rich, failedComponent))
                    fragment = (richValue.Ordinal, richValue.Character);
                string? componentProperty = failedMatrixExpression is { } matrixValue && ReferenceEquals(matrixValue.Matrix, failedComponent)
                    ? matrixValue.Property : null;
                if (failedChartExpression is { } chartValue && ReferenceEquals(chartValue.Chart, failedComponent))
                    componentProperty = chartValue.Property;
                if (failedCellCondition is { } conditionValue && ReferenceEquals(conditionValue.Table, failedComponent) && ReferenceEquals(conditionValue.Cell, failedCell))
                    componentProperty = $"ConditionalFormats/{conditionValue.Ordinal + 1}/Condition";
                if (failedComponentCondition is { } componentCondition && ReferenceEquals(componentCondition.Component, failedComponent))
                    componentProperty = $"ConditionalFormats/{componentCondition.Ordinal + 1}/Condition";
                if (failedMatrixCorner is { } cornerValue && ReferenceEquals(cornerValue.Matrix, failedComponent))
                {
                    componentProperty = cornerValue.Property;
                    fragment = (cornerValue.Ordinal, cornerValue.Character);
                }
                PublishRuntimeExpressionFailure(owner, version, (failedComponent, failedCell, fragment, componentProperty));
            }
            throw;
        }

        EnsurePreviewDataVersion(version);

        if (OperatingSystem.IsBrowser() && _browserRuntime is not null)
        {
            await PrepareColorKeysAsync(layoutDocument);
            EnsurePreviewDataVersion(version);
        }
        return new RenderContext
        {
            LayoutDocument = layoutDocument,
            Format = format,
            Title = Report.Name,
            Author = Report.Author,
            Subject = Report.Description,
            Keywords = Report.Keywords,
            Creator = Report.Creator,
        };
    }

    /// <summary>按全报表名称空间为新增对象选择空闲序号，避免跨带、删除后再添加和容器内连续放置时重名。</summary>
    private string CreateComponentName(string prefix)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var page in Report.Pages)
        {
            names.Add(page.Name);
            foreach (var band in page.Bands) names.Add(band.Name);
        }
        var components = EnumerateComponents(Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        foreach (var component in components)
        {
            names.Add(component.Name);
            if (component is not TableObject table) continue;
            foreach (var row in table.Rows)
            foreach (var cell in row.Cells.Concat(row.CoveredCells.Select(item => item.Cell)))
            {
                if (cell.Name is not null) names.Add(cell.Name);
                foreach (var child in cell.Components) names.Add(child.Name);
            }
        }
        int suffix = 1;
        while (names.Contains(prefix + suffix)) suffix++;
        return prefix + suffix;
    }

    private static ReportDocument CreateDefaultReport()
    {
        // 结构与桌面空白设计共用产品工厂；网页原有示例数据在此显式添加，不污染业务空白草稿。
        ReportDocument report = ReportDocumentFactory.CreateBlank();
        report.Pages[0].Bands[1].DataSourceName = "Data";
        report.DataSources.Add(new ReportDataSource
        {
            Name = "Data",
            Kind = ReportDataSourceKind.Json,
            Source = "[{\"Name\":\"示例\",\"Quantity\":1,\"Amount\":99.00}]",
        });

        return report;
    }

    private static int GetTableColumnCount(TableObject table)
    {
        int logicalColumns = BuildTableCellPlacements(table).Select(item => item.Column + item.ColumnSpan).DefaultIfEmpty(0).Max();
        return Math.Max(1, Math.Max(table.Columns.Count, logicalColumns));
    }
}
