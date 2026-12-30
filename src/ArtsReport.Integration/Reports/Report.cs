using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using ArtsReport.Application;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Export.Common;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Printing.Platform;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Scripting.DisplayRules;
using ArtsReport.Serialization;

namespace ArtsReport.Integration;

/// <summary>业务系统的报表入口；单实例串行使用，预览和打印无需 HTTP 或 WebView。</summary>
public partial class Report : IDisposable, IReportScriptHost
{
    private readonly ReportTemplateService _templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
    private readonly ReportDataResolveOptions _data = new();
    private readonly List<Assembly> _assemblies = [];
    private readonly IPrintService _printing;
    private ReportDocument? _document;
    // 原始格式与保存目标可以不同，尤其是从字符串或流打开后再进入设计器。
    private bool _loadedFromFrx;
    private bool _disposed;

    /// <summary>创建报表，可注入 UI 及打印适配器；不启动任何服务。</summary>
    public Report(IReportWindowService? windows = null, IPrintService? printing = null)
    {
        Windows = windows;
        HasPreviewPrinter = printing is not null;
        _printing = printing ?? new PlatformPrintService();
    }
    /// <summary>窗口适配器；无 UI 宿主也可加载、渲染和打印。</summary>
    public IReportWindowService? Windows { get; set; }

    /// <summary>本实例后续取数的绑定策略，默认保护汇总列。切换后需重新准备，已生成的页面不变。</summary>
    public ReportBindingMode BindingMode
    {
        get { ThrowIfDisposed(); return _data.BindingMode; }
        set { ThrowIfDisposed(); _data.BindingMode = value; }
    }
    /// <summary>当前模板，尚未加载时明确失败。</summary>
    public ReportDocument Document => _document ?? throw new InvalidOperationException("请先加载模板。");

    /// <summary>旧宿主在每次准备前指定的页码语言资源。该模式遵循模板的遍数，原生入口继续自动统计页数。</summary>
    internal Func<int, int?, string>? LegacyPageNumberFormatter { get; set; }

    /// <summary>由旧桌面入口指定普通文本的换行和裁剪语义，不影响直接调用集成层的用户。</summary>
    internal bool UseLegacyTextLayout { get; set; }

    /// <summary>旧桌面宿主可按已加载模板的资源边界提供本地图片字节。其他入口不进行任何文件解析。</summary>
    internal Func<string, byte[]?>? ReadLegacyPicture { get; set; }

    /// <summary>按明细键命中后才取图，路径原文不传给渲染器。内存图片与宿主提供的文件使用相同的格式和像素限制。</summary>
    /// <param name="value">本轮字典内的图片列值。</param>
    /// <returns>通过校验的内嵌位图，缺失时返回空字符串。</returns>
    private string ResolveRowPicture(object value)
    {
        if (ReadLegacyPicture is { } read && value is string path && Path.IsPathFullyQualified(path))
            return read(path) is { } bytes ? FrxReportTemplateSerializer.ResolveEmbeddedPicture(bytes) : "";
        return FrxReportTemplateSerializer.ResolveEmbeddedPicture(value);
    }

    /// <summary>加载模板，拒绝已诊断的有损导入；成功才替换模型，保留已注册数据与参数。</summary>
    public async Task LoadAsync(string path, CancellationToken cancellationToken = default)
        => await LoadAsync(path, new ReportLoadOptions { RejectUnsupportedContent = true }, cancellationToken).ConfigureAwait(false);

    /// <summary>按显式严格选项从文件加载模板，可选择迁移原生FRX业务层级；成功后才替换文档，文件流由模板服务释放。</summary>
    /// <param name="path">宿主授权的本地模板路径；不代表允许网页传入任意路径。</param>
    /// <param name="options">必须保持RejectUnsupportedContent=true；诊断返回此对象，不修改调用方选项。</param>
    /// <param name="cancellationToken">预取消在文件打开前失败；解析取消不替换原文档或准备结果。</param>
    public async Task LoadAsync(string path, ReportLoadOptions options, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); ValidateRuntimeLoadOptions(options);
        cancellationToken.ThrowIfCancellationRequested();
        string fullPath=Path.GetFullPath(path);
        ReplaceDocument(await _templates.LoadAsync(fullPath, options, cancellationToken).ConfigureAwait(false), options.LoadedFormat);
        _templateFilePath=fullPath;
    }
    /// <summary>加载内存模板，拒绝已诊断的有损导入，失败时保留当前文档；宽松审阅请直接读取模板服务的诊断。</summary>
    public async Task LoadContentAsync(string content, string fileName, CancellationToken cancellationToken = default)
        => await LoadContentAsync(content, fileName, new ReportLoadOptions { RejectUnsupportedContent = true }, cancellationToken).ConfigureAwait(false);

    /// <summary>按显式加载选项迁移内存模板；业务入口必须保持RejectUnsupportedContent=true。迁移成功后才替换文档，失败保留已有模板和准备结果。</summary>
    /// <param name="content">模板正文，不是文件路径。</param>
    /// <param name="fileName">用于识别格式的文件名。</param>
    /// <param name="options">严格加载选项，可显式开启原生业务层级迁移；诊断保存在此对象。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task LoadContentAsync(string content, string fileName, ReportLoadOptions options, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ValidateRuntimeLoadOptions(options);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(content));
        ReplaceDocument(await _templates.LoadAsync(stream, fileName, options, cancellationToken).ConfigureAwait(false), options.LoadedFormat);
    }

    /// <summary>文件与正文入口共用严格选项边界；宽松审阅只能直接使用低层模板服务，不在业务运行入口绕过诊断。</summary>
    private static void ValidateRuntimeLoadOptions(ReportLoadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.RejectUnsupportedContent) throw new ArgumentException("业务报表入口不能关闭严格导入检查。", nameof(options));
    }
    /// <summary>注册业务序列及显式投影，不反射未知业务成员；接受后撤销同名源的旧ADO表关系身份。</summary>
    public void RegisterData<T>(string name, IEnumerable<T> source, Func<T, IDictionary<string, object?>> project)
    { ThrowIfDisposed(); _data.SetObjectSource(name, source, project); _data.InlineJsonSources.Remove(name); RetireTableBinding(name); }

    /// <summary>按模板数据源名注册JSON正文，解析延迟到Prepare；覆盖原SQL/对象来源，不读路径、不写模板。同名对象/JSON注册以最后一次有效注册为准，禁用源不自动启用。</summary>
    /// <param name="name">模板中的数据源名，不是显示别名或连接名。</param>
    /// <param name="json">JSON正文；原Json源仍应用其Query，跨种类覆盖不执行原查询。</param>
    public void RegisterJsonData(string name, string json)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(name); ArgumentNullException.ThrowIfNull(json);
        _data.InlineJsonSources[name] = json; _data.ObjectSources.Remove(name); RetireTableBinding(name);
    }

    /// <summary>替换指定表在下一次准备时必须提供的直接输入列，保留其他列的默认校验策略。</summary>
    /// <param name="sourceName">模板中已启用的数据源内部名称。</param>
    /// <param name="fieldNames">字段内部名。空列表撤销该表的额外要求，显式空值仍视为已传列。</param>
    public void SetRequiredFields(string sourceName, params string[] fieldNames)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentNullException.ThrowIfNull(fieldNames);
        foreach (string name in fieldNames) ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(fieldNames));
        if (fieldNames.Length == 0) _data.RequiredFields.Remove(sourceName);
        else _data.RequiredFields[sourceName] = fieldNames.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>登记可信业务程序集供宿主脚本引用。</summary>
    public void RegisterAssembly(Assembly assembly)
    { ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(assembly); if (!_assemblies.Contains(assembly)) _assemblies.Add(assembly); }
    /// <summary>设置运行时参数，不改模板默认值。</summary>
    public void SetParameter(string name, object? value)
    { ThrowIfDisposed(); _data.Parameters.Set(name, value); _scriptContext?.Parameters.Set(name, value); }

    /// <summary>执行宿主明确提供的可信 C#，不自动执行模板脚本；程序集引用不是安全沙箱。</summary>
    /// <exception cref="PlatformNotSupportedException">当前运行时需要独立 ScriptHost，但未随应用部署或无法启动。</exception>
    public Task<object?> ExecuteScriptAsync(string script, CancellationToken cancellationToken = default) =>
        !CSharpReportScriptEngine.IsIncluded
            ? Task.FromException<object?>(new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable))
            : RuntimeFeature.IsDynamicCodeSupported
            ? ExecuteLocalScriptAsync(script, cancellationToken)
            : ExecuteRemoteScriptAsync(script, cancellationToken);

    /// <summary>普通应用和独立宿主复用一次性脚本执行管线，独立宿主沿用请求的超时预算。</summary>
    private async Task<object?> ExecuteLocalScriptAsync(string script, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        ThrowIfDisposed();
        ReportParameterBag parameters = CreateParameters();
        Dictionary<string, object?> before = SnapshotParameters(parameters);
        // Report桥与Parameters全局使用同一批值，不能在脚本结束时以旧默认值覆盖Report.SetParameterValue。
        ScriptExecutionOptions options = new() { AllowScriptExecution = true, ExecutionContext = new ReportExecutionContext { Parameters = parameters }, ReportHost = new ActiveScriptHost(this, cancellationToken, parameters) };
        if (timeout.HasValue) options.Timeout = timeout.Value;
        options.References.AddRange(ResolveScriptReferences(cancellationToken));
        object? result = await new CSharpReportScriptEngine().ExecuteAsync(script, options, cancellationToken).ConfigureAwait(false);
        foreach (string name in parameters.Names)
            if (!before.TryGetValue(name, out object? original) || !Equals(original, parameters.Get(name))) _data.Parameters.Set(name, parameters.Get(name));
        return result;
    }
    /// <summary>重新解析数据并分页，成功后发布预处理结果；不启动浏览器。</summary>
    public Task<ReportLayoutDocument> PrepareAsync(CancellationToken cancellationToken = default) => PrepareAsync(false, cancellationToken);

    private async Task<ReportLayoutDocument> BuildLayoutAsync(CancellationToken cancellationToken, int? pageLimit = null, PrintContinuation? continuation = null)
    {
        ThrowIfDisposed();
        ValidateGraphDocument(Document);
        ValidateSavedGraphBindings();
        SyncScriptParameters();
        ReportParameterBag runtimeParameters = CreateParameters();
        ReportDataResolveOptions data = new()
        {
            BindingMode = _data.BindingMode,
            Parameters = runtimeParameters,
            ObjectSources = _data.ObjectSources,
            InlineJsonSources = _data.InlineJsonSources,
            CreateDbConnection = BuildRuntimeDbConnectionFactory(Document, runtimeParameters),
        };
        foreach (var pair in _data.RequiredFields) data.RequiredFields.Add(pair.Key, pair.Value);
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(Document, data, cancellationToken).ConfigureAwait(false);
        BindScriptContext(context);
        BasicReportExpressionEvaluator evaluator = new();
        ReportDocument owner = Document;
        // 原生分页声明仅从本轮已解析的标量构造，受信任脚本会话不叠加静态规则。
        bool nativeRules = _scriptSession is null && _remoteScript is null;
        var bandRules = nativeRules ? NativePageBandRules.Create(owner, context, cancellationToken) : null;
        ImageCacheDeclaration? images = null;
        var appearance = nativeRules ? NativeRowAppearanceRules.Create(owner, cancellationToken, out images) : null;
        var pageFormatter = LegacyPageNumberFormatter;
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(owner, new ReportLayoutOptions
        {
            PageLimit = pageLimit,
            Continuation = continuation,
            AutoCalculateTotalPages = pageFormatter is null,
            UseLegacyTextLayout = UseLegacyTextLayout,
            ExecutionContext = context, TextMeasurer = new SkiaReportTextMeasurer(), ResolveSubreport = Document.ResolveSubreport,
            // 图片字典与分类汇总的类声明互斥，只有完整识别后才绑定当前内存表。
            ResolveDisplayValue = images?.Bind(owner, context, ResolveRowPicture, cancellationToken)
                ?? (nativeRules ? NativeDisplayRules.Create(owner, cancellationToken) : null),
            ResolveRowAppearance = appearance,
            ResolveRightToLeft = nativeRules ? NativeRowDirectionRules.Create(owner, cancellationToken) : null,
            PageChildVisibility = bandRules?.Visibility,
            RecordBreakIntervals = bandRules?.PageSizes,
            EvaluateExpression = (expression, execution) => nativeRules
                ? evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = execution, FormatPageNumber = pageFormatter })
                : EvaluateScriptExpression(expression, execution),
            ComponentFailure = (component, _) => ObservePreparationFailure(owner, component, default),
            ComponentConditionFailure = (component, ordinal, _) => ObservePreparationFailure(owner, component, ($"ConditionalFormats/{ordinal}/Condition", null, null)),
            TextExpressionFailure = (text, ordinal, character, _) => ObservePreparationFailure(owner, text, ("Text", ordinal, character)),
            TableCellFailure = (table, cell, _) => ObservePreparationTableFailure(owner, table, cell, default),
            TableCellExpressionFailure = (table, cell, position, _) => ObservePreparationTableFailure(owner, table, cell, ("Text", position.Ordinal, position.Character)),
            TableCellConditionFailure = (table, cell, ordinal, _) => ObservePreparationTableFailure(owner, table, cell, ($"ConditionalFormats/{ordinal}/Condition", null, null)),
            // 角色/系列定位标记沿布局观察器原约定，不把它们转换为普通Table坐标或业务行号。
            MatrixExpressionFailure = (matrix, property, _) => ObservePreparationFailure(owner, matrix, (property, null, null)),
            MatrixCornerExpressionFailure = (matrix, property, position, _) => ObservePreparationFailure(owner, matrix, (property + "/Text", position.Ordinal, position.Character)),
            ChartExpressionFailure = (chart, property, _) => ObservePreparationFailure(owner, chart, (property, null, null)),
            RichTextExpressionFailure = (rich, position, _) => ObservePreparationFailure(owner, rich, ("Content", position.Ordinal, position.Character)),
        }, cancellationToken).ConfigureAwait(false);
        if (_remoteScript is not null) await _remoteScript.EndLayoutAsync(context, cancellationToken).ConfigureAwait(false);
        return layout;
    }
    /// <summary>无 UI 输出 HTML、PDF、XLSX、DOCX、CSV、SVG 或 PNG，复用应用层的统一导出器注册。</summary>
    public async Task<RenderResult> RenderAsync(RenderFormat format, CancellationToken cancellationToken = default) =>
        await RenderLayoutAsync(await PrepareAsync(cancellationToken).ConfigureAwait(false), format, cancellationToken).ConfigureAwait(false);
    /// <summary>将已分页布局中的单页转换为 PNG，供原生 Image 控件显示。</summary>
    public async Task<byte[]> RenderPageAsync(ReportLayoutDocument layout, int pageIndex, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(layout);
        if ((uint)pageIndex >= (uint)layout.Pages.Count) throw new ArgumentOutOfRangeException(nameof(pageIndex), "预览页码超出范围。");
        FpxReportInfo info = ReferenceEquals(layout, _prepared) ? _preparedInfo : CaptureDocumentInfo();
        RenderContext context = CreateRenderContext(new ReportLayoutDocument { Pages = [layout.Pages[pageIndex]] }, RenderFormat.Png, info);
        context.Purpose = Layout.Output.RenderPurpose.Preview;
        return (await RenderLayoutAsync(context, cancellationToken).ConfigureAwait(false)).Content;
    }
    /// <summary>按格式导出内存模板正文，不包含编码BOM字符、不代表已落盘；流/文件/Base64的原字节编码另循各自契约。</summary>
    public async Task<string> SaveContentAsync(string fileName, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return await SaveTemplateContentAsync(Document, fileName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>窗口使用的设计草稿；未加载时生成统一空白模板，但不改变Report、准备结果或业务绑定。</summary>
    internal async Task<string> GetDesignerTemplateContentAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        const string fileName = "report.artsreport.json";
        var draft = _document ?? ReportDocumentFactory.CreateBlank();
        if (_loadedFromFrx)
        {
            // 宿主的 FRX 运行模型会将本表引用缩写为 Fields。只在独立草稿上恢复表名，不改正在预览的模型。
            using MemoryStream buffer = new();
            await _templates.SaveAsync(buffer, fileName, draft, cancellationToken: cancellationToken).ConfigureAwait(false);
            buffer.Position = 0;
            draft = await _templates.LoadAsync(buffer, fileName, cancellationToken: cancellationToken).ConfigureAwait(false);
            FrxReportTemplateSerializer.QualifyDesignerFields(draft);
        }
        return await SaveTemplateContentAsync(draft, fileName, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> SaveTemplateContentAsync(ReportDocument document, string fileName, CancellationToken cancellationToken)
    {
        using MemoryStream stream = new();
        await _templates.SaveAsync(stream, fileName, document, cancellationToken: cancellationToken).ConfigureAwait(false);
        // BOM属于字节编码而不是正文；不能把它变成字符串首字符，否则调用方以带BOM编码写文件时会重复。
        // 仅处理文档开头的一次UTF8前导；业务字段内的U+FEFF、流/文件/Base64字节协议均保持原样。
        byte[] bytes = stream.ToArray();
        int offset = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
    }
    /// <summary>当前模板的默认队列名，须在加载模板后设置。空白表示使用系统默认队列，不改变系统设置或之前已准备的批次。</summary>
    public string? DefaultPrinterName
    {
        get => Document.DefaultPrinterName;
        set => Document.DefaultPrinterName = value;
    }

    /// <summary>枚举系统打印机，不据此推断在线状态。</summary>
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default)
    { ThrowIfDisposed(); return _printing.GetPrintersAsync(cancellationToken); }
    /// <summary>无需选机对话框，准备当前报表并将分页布局提交给打印服务。</summary>
    /// <param name="options">本次的 PrinterName 优先，留空时依次使用模板默认打印机和系统默认队列。</param>
    /// <param name="cancellationToken">准备或提交前可取消，已发送的作业不能保证撤回。</param>
    /// <returns>实际打印服务回执，不表示已经出纸。</returns>
    public async Task<PrintResult> PrintAsync(PrintOptions? options = null, CancellationToken cancellationToken = default)
    {
        // 仅准备一次后委托标准准备打印，打印布局和作业名必须属于同一快照，不能重读已被Finish事件修改的模板。
        await PrepareAsync(cancellationToken).ConfigureAwait(false);
        return await PrintPreparedAsync(options, cancellationToken).ConfigureAwait(false);
    }
    /// <summary>在 UI 线程调用，显示宿主原生预览。</summary>
    public Task ShowAsync(CancellationToken cancellationToken = default) { ThrowIfDisposed(); return RequireWindows().ShowAsync(this, cancellationToken); }
    /// <summary>在 UI 线程打开设计器。已注册整表覆盖全部启用源时，F5 默认使用打开窗口时的临时快照。</summary>
    /// <remarks>仅传入允许设计人员查看的数据。可调用 <see cref="ClearDesignerPreviewData"/> 只传字段，
    /// 或调用 <see cref="SetDesignerPreviewDataAsync"/> 改用脱敏样本。运行参数和样本行不会随模板保存。</remarks>
    public Task DesignAsync(CancellationToken cancellationToken = default) { ThrowIfDisposed(); return RequireWindows().DesignAsync(this, cancellationToken); }
    /// <summary>简写预览入口，返回任务，调用方应 await。</summary>
    public Task Show(CancellationToken cancellationToken = default) => ShowAsync(cancellationToken);
    /// <summary>简写打印入口，返回真实打印结果，调用方应 await。</summary>
    public Task<PrintResult> Print(PrintOptions? options = null, CancellationToken cancellationToken = default) => PrintAsync(options, cancellationToken);
    /// <summary>简写设计入口，当前仍使用 WebView，调用方应 await。</summary>
    public Task Design(CancellationToken cancellationToken = default) => DesignAsync(cancellationToken);
    private IReportWindowService RequireWindows() => Windows ?? throw new InvalidOperationException("请设置当前 UI 框架的窗口适配器。");
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    private void ReplaceDocument(ReportDocument document, TemplateFormat format = TemplateFormat.Auto)
    {
        EnsurePreparationIdle();
        GraphLoadTransition transition = PlanGraphLoad(document);
        EnsurePreparationIdle();
        CommitDocument(document,transition);
        _loadedFromFrx = format == TemplateFormat.Frx;
        ResetDesignerPreviewData(false);
        _suppressTablePreview = false;
        _templateFilePath=null;
        _createDesignerFile=null;
        _createOnSave = false;
    }
    private void CommitDocument(ReportDocument document,GraphLoadTransition transition)
    {
        RetireRetainedScript();
        // 设计保存同样替换模型，立即释放旧值；受控模式不能因此静默退回模板取数。
        ResetDesignerPreviewData(_designerPreviewRequired);
        _document = document; CommitGraphLoad(transition); _registeredTables.Clear(); _allowScriptExecution = false;
        _loadedFromFrx = false;
        // 只在模板替换完成后更新加载来源，不能由准备缓存的有无倒推出最近加载类型。
        lock (_preparationGate) { _isLoadPrepared = false; _needRefresh = false; _lastPreparationDiagnostic = null; }
    }
    private ReportParameterBag CreateParameters()
    {
        ReportParameterBag parameters = ReportParameterBag.FromDefinitions(Document.Parameters);
        foreach (string name in _data.Parameters.Names) parameters.Set(name, _data.Parameters.Get(name));
        return parameters;
    }
    /// <summary>只复制当前模型已有字段；外部布局单页渲染允许没有模板，不能为读信息新增加载要求或生成日期。</summary>
    private FpxReportInfo CaptureDocumentInfo() => _document is { } document ? new()
    {
        Name = document.Name, Author = document.Author, Description = document.Description,
        Keywords = document.Keywords, Creator = document.Creator, DefaultPrinterName = document.DefaultPrinterName,
    } : new();
    /// <summary>普通导出和准备导出共用信息映射；CreatorVersion和不透明日期不冒充应用名/PDF时间戳。</summary>
    private static RenderContext CreateRenderContext(ReportLayoutDocument layout, RenderFormat format, FpxReportInfo info, object? options = null) => new()
    {
        LayoutDocument = layout, Format = format, Title = info.Name, Author = info.Author,
        Subject = info.Description, Keywords = info.Keywords, Creator = info.Creator, FormatOptions = options,
    };
    private Task<RenderResult> RenderLayoutAsync(ReportLayoutDocument layout, RenderFormat format, CancellationToken token, FpxReportInfo? info = null) =>
        RenderLayoutAsync(CreateRenderContext(layout, format, info ?? (ReferenceEquals(layout, _prepared) ? _preparedInfo : CaptureDocumentInfo())), token);
    private static Task<RenderResult> RenderLayoutAsync(RenderContext context, CancellationToken token) => ReportRenderServiceFactory.CreateDefault().RenderAsync(context, token);
    /// <summary>关闭实例并请求取消活动准备；业务绑定等读取退出后释放，不强杀宿主读取。</summary>
    public void Dispose()
    {
        lock (_preparationGate)
        {
            if (_disposed) return; _disposed = true; ResetDesignerPreviewData(false); _registeredTables.Clear(); _prepared = null; _preparedInfo = new(); _preparedHasUnmappedMetadata = false; _lastPreparationDiagnostic = null;
            // 发布/释放共用状态锁，防止FPX读取结束后把已释放缓存重新写回；活动准备仍由原finally释放。
            if (_preparationCancellation is null)
            {
                ReleaseDisposedBindings();
            }
        }
        CancelCurrentPreparation();
        _standaloneScript?.Dispose();
    }
}
