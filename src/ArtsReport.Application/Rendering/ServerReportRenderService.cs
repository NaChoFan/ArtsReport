using System.Text;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Data;
using ArtsReport.Export.Common;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Word;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Server;

/// <summary>
/// 提供不依赖Web宿主的报表预览和导出编排，由Server与Native共用；保留历史命名空间以兼容调用方。
/// </summary>
/// <remarks>运行时拒绝已诊断的不支持内容，不代表对全部未知FRX属性均已验证。宽松审阅请直接使用ReportTemplateService并保留诊断及原始FRX。</remarks>
public sealed class ServerReportRenderService
{
    private readonly ReportTemplateService _templateService;
    private readonly ReportDataService _dataService;
    private readonly IReportLayoutEngine _layoutEngine;
    private readonly ReportRenderService _renderService;
    private readonly IReportExpressionEvaluator _expressionEvaluator;

    /// <summary>
    /// 初始化 <see cref="ServerReportRenderService"/> 类的新实例。
    /// </summary>
    public ServerReportRenderService()
        : this(
            // 兼容适配器由上层宿主注册，不能让Serialization反向依赖FRX模块。
            new ReportTemplateService([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]),
            new ReportDataService(),
            new ReportLayoutEngine(),
            ReportRenderServiceFactory.CreateDefault(),
            new BasicReportExpressionEvaluator())
    {
    }

    /// <summary>
    /// 初始化 <see cref="ServerReportRenderService"/> 类的新实例。
    /// </summary>
    /// <param name="templateService">模板服务。</param>
    /// <param name="dataService">数据服务。</param>
    /// <param name="layoutEngine">布局引擎。</param>
    /// <param name="renderService">渲染服务。</param>
    /// <param name="expressionEvaluator">表达式求值器。</param>
    public ServerReportRenderService(
        ReportTemplateService templateService,
        ReportDataService dataService,
        IReportLayoutEngine layoutEngine,
        ReportRenderService renderService,
        IReportExpressionEvaluator expressionEvaluator)
    {
        _templateService = templateService;
        _dataService = dataService;
        _layoutEngine = layoutEngine;
        _renderService = renderService;
        _expressionEvaluator = expressionEvaluator;
    }

    /// <summary>
    /// 生成 HTML 预览。
    /// </summary>
    /// <param name="request">渲染请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>HTML 预览结果。</returns>
    public async Task<ServerReportRenderResult> RenderHtmlAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "preview.html");
    }

    /// <summary>
    /// 生成 PDF 文件。
    /// </summary>
    /// <param name="request">渲染请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>PDF 生成结果。</returns>
    public async Task<ServerReportRenderResult> ExportPdfAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Pdf, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.pdf");
    }

    /// <summary>使用模板正文和命名行集生成打印用 PDF，按打印条件过滤组件。此入口不会访问本机打印机。</summary>
    /// <param name="request">宿主按模板编号取得的正文与业务数据。无数据源时也须提供空行集字典。</param>
    /// <param name="cancellationToken">取消模板加载、布局和 PDF 生成。</param>
    /// <returns>可交给客户端打印代理的 PDF 文件。</returns>
    /// <exception cref="ServerReportException">传入路径、单源字段、未完整提供行集或报表生成失败。</exception>
    public async Task<ServerReportRenderResult> RenderPrintPdfAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DataSources is null) throw new ServerReportException("打印请求必须提供命名行集，无数据源时请传空对象。");
        RenderResult result = await RenderAsync(request, RenderFormat.Pdf, cancellationToken, RenderPurpose.Print).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "print.pdf");
    }

    /// <summary>
    /// 生成 XLSX 工作簿。
    /// </summary>
    /// <param name="request">渲染请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>XLSX 生成结果。</returns>
    public async Task<ServerReportRenderResult> ExportXlsxAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Xlsx, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.xlsx");
    }
    /// <summary>生成 DOCX 文档。</summary>
    /// <param name="request">渲染请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>DOCX 生成结果。</returns>
    public async Task<ServerReportRenderResult> ExportDocxAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Docx, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.docx");
    }

    /// <summary>生成 CSV 数据文件。</summary>
    public async Task<ServerReportRenderResult> ExportCsvAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Csv, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.csv");
    }

    /// <summary>生成 SVG 矢量文件。</summary>
    public async Task<ServerReportRenderResult> ExportSvgAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Svg, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.svg");
    }

    /// <summary>生成 PNG 图片文件。</summary>
    public async Task<ServerReportRenderResult> ExportPngAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Png, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.png");
    }

    /// <summary>生成 OpenDocument Spreadsheet (.ods) 工作簿。</summary>
    public async Task<ServerReportRenderResult> ExportOdsAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Ods, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.ods");
    }

    /// <summary>生成 RTF 富文本文档。</summary>
    public async Task<ServerReportRenderResult> ExportRtfAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Rtf, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.rtf");
    }

    /// <summary>生成 OpenDocument Text (.odt) 原生文字文档。</summary>
    public async Task<ServerReportRenderResult> ExportOdtAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Odt, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.odt");
    }

    /// <summary>生成 SpreadsheetML 报表 XML 表格文档。</summary>
    public async Task<ServerReportRenderResult> ExportXmlAsync(ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        RenderResult result = await RenderAsync(request, RenderFormat.Xml, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, "report.xml");
    }

    /// <summary>从已授权的模板与数据生成 JSON 报表数据或位图，文件扩展名由受支持格式决定。</summary>
    /// <param name="request">沿用现有模板和数据解析策略的渲染请求。</param>
    /// <param name="format">JSON、JPEG、WebP、BMP 或 TIFF 中的一种。</param>
    /// <param name="cancellationToken">贯穿准备和导出的取消令牌。</param>
    /// <returns>有效文件名、媒体类型和编码后的内容。</returns>
    /// <exception cref="ArgumentOutOfRangeException">传入其他格式时不执行报表。</exception>
    public async Task<ServerReportRenderResult> ExportDataOrImageAsync(ServerReportRenderRequest request, RenderFormat format,
        CancellationToken cancellationToken = default)
    {
        if (format is not (RenderFormat.Json or RenderFormat.Jpeg or RenderFormat.WebP or RenderFormat.Bmp or RenderFormat.Tiff))
            throw new ArgumentOutOfRangeException(nameof(format), "仅允许导出 JSON、JPEG、WebP、BMP 或 TIFF。");
        return await ExportAdditionalAsync(request, format, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按扩展格式清单执行一次下载。保留历史格式入口及其原有参数约束。</summary>
    /// <param name="request">已由宿主授权的报表生成请求。</param>
    /// <param name="format">明确注册的扩展格式，文件名以小写枚举名为后缀。</param>
    /// <param name="cancellationToken">贯穿取数、准备及编码的取消令牌。</param>
    /// <returns>可直接响应给下载请求的文件。</returns>
    /// <exception cref="ArgumentOutOfRangeException">传入未注册的扩展格式。</exception>
    public async Task<ServerReportRenderResult> ExportAdditionalAsync(ServerReportRenderRequest request, RenderFormat format,
        CancellationToken cancellationToken = default)
    {
        if (!ExtendedReportFormats.Formats.Contains(format)) throw new ArgumentOutOfRangeException(nameof(format));
        RenderResult result = await RenderAsync(request, format, cancellationToken).ConfigureAwait(false);
        return new ServerReportRenderResult(result.Content, result.ContentType, $"report.{format.ToString().ToLowerInvariant()}");
    }

    /// <summary>共用模板加载、数据绑定与分页。原生打印可直接消费布局，无须先运行文件导出器。</summary>
    /// <param name="request">本次模板、业务数据和参数。</param>
    /// <param name="cancellationToken">加载与分页期间的取消令牌。</param>
    /// <returns>含元数据及默认打印机的报表，以及尚未按输出用途筛选的分页布局。</returns>
    internal async Task<(ReportDocument Report, ReportLayoutDocument Layout)> PrepareLayoutAsync(
        ServerReportRenderRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.DataSources is not null && (request.TemplatePath is not null || request.DataJson is not null || request.DataSourceName is not null))
            throw new ServerReportException("命名行集只接受模板正文，不能同时指定模板路径或单源字段。");
        ReportDocument report = await LoadReportAsync(request, cancellationToken).ConfigureAwait(false);
        ReportExecutionContext executionContext = await ResolveDataAsync(report, request, cancellationToken).ConfigureAwait(false);
        ReportLayoutDocument layout = await _layoutEngine.LayoutAsync(report, new ReportLayoutOptions
        {
            TextMeasurer = new SkiaReportTextMeasurer(),
            ExecutionContext = executionContext,
            EvaluateExpression = EvaluateExpression,
            ResolveSubreport = report.ResolveSubreport,
        }, cancellationToken).ConfigureAwait(false);

        // 布局阶段才会解析字段及表达式中的图片地址，须在输出器尝试本地文件之前统一检查。
        if (request.DataSources is not null) InlineReportData.CheckImages(layout, cancellationToken);
        return (report, layout);
    }

    /// <summary>以独立布局生成文件响应，打印代理和导出共用 PDF 渲染器，但保留各自的输出条件。</summary>
    /// <param name="request">本次模板和数据，不在请求间缓存。</param>
    /// <param name="format">目标格式。</param>
    /// <param name="cancellationToken">贯穿业务数据处理与渲染的取消令牌。</param>
    /// <param name="purpose">指定打印用途；默认按 HTML 预览和其他格式导出区分。</param>
    /// <returns>渲染后的内容及媒体类型。</returns>
    private async Task<RenderResult> RenderAsync(ServerReportRenderRequest request, RenderFormat format, CancellationToken cancellationToken,
        RenderPurpose? purpose = null)
    {
        try
        {
            var (report, layoutDocument) = await PrepareLayoutAsync(request, cancellationToken).ConfigureAwait(false);
            return await _renderService.RenderAsync(new RenderContext
            {
                LayoutDocument = layoutDocument,
                Format = format,
                Purpose = purpose ?? (format == RenderFormat.Html ? RenderPurpose.Preview : RenderPurpose.Export),
                Title = report.Name,
                Author = report.Author,
                Subject = report.Description,
                Keywords = report.Keywords,
                Creator = report.Creator,
                // HTTP 仅接受安全的打印缩放选项，不能把导出器完整策略暴露成公式执行授权。
                FormatOptions = format switch
                {
                    RenderFormat.Pdf => request.PdfOptions,
                    RenderFormat.Xlsx => new XlsxExportOptions { FitToPage = request.XlsxFitToPage, RichTextAsDrawing = request.XlsxRichTextAsDrawing,
                        CellPaddingMode = request.XlsxCellPaddingOverlay ? XlsxCellPaddingMode.DrawingOverlay : XlsxCellPaddingMode.Reject },
                    _ => null,
                },
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (ServerReportException)
        {
            throw;
        }
        catch (ReportTemplateSerializationException exception)
        {
            throw new ServerReportException("REPORT_TEMPLATE_INVALID", $"模板加载失败：{exception.Message}", exception);
        }
        catch (ReportDataSourceException exception)
        {
            throw new ServerReportException("REPORT_DATA_INVALID", $"数据源解析失败：{exception.Message}", exception);
        }
        catch (ReportLayoutException exception)
        {
            throw new ServerReportException("REPORT_LAYOUT_FAILED", $"报表布局失败：{exception.Message}", exception);
        }
        catch (ReportRenderingException exception)
        {
            throw new ServerReportException("REPORT_RENDER_FAILED", $"报表渲染失败：{exception.Message}", exception);
        }
    }

    private async Task<ReportDocument> LoadReportAsync(ServerReportRenderRequest request, CancellationToken cancellationToken)
    {
        // 运行时不能把已知未实现的FRX行为降级成看似成功的报表；宽松审阅应使用低层模板服务并读取诊断。
        ReportLoadOptions options = new() { RestoreNativeCellPadding = request.RestoreNativeCellPadding, RejectUnsupportedContent = true };
        if (!string.IsNullOrWhiteSpace(request.TemplatePath))
        {
            if (!File.Exists(request.TemplatePath))
            {
                throw new ServerReportException($"模板文件不存在：{request.TemplatePath}");
            }

            return await _templateService.LoadAsync(request.TemplatePath, options, cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(request.TemplateContent))
        {
            throw new ServerReportException("必须提供模板文件路径或模板内容。");
        }

        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(request.TemplateContent));
        return await _templateService.LoadAsync(stream, request.TemplateFileName, options, cancellationToken).ConfigureAwait(false);
    }

    private static void ApplyRuntimeJsonData(ReportDocument report, ServerReportRenderRequest request, ReportDataResolveOptions options)
    {
        if (string.IsNullOrWhiteSpace(request.DataJson))
        {
            return;
        }

        ReportDataSource dataSource = ResolveRuntimeDataSource(report, request.DataSourceName);
        dataSource.Kind = ReportDataSourceKind.Json;
        // DataJson是正文，不写进具有文件路径兼容语义的Source，避免请求误读宿主文件。
        options.InlineJsonSources[dataSource.Name] = request.DataJson;
        dataSource.Query = null;
    }

    private static ReportDataSource ResolveRuntimeDataSource(ReportDocument report, string? dataSourceName)
    {
        if (!string.IsNullOrWhiteSpace(dataSourceName))
        {
            ReportDataSource namedDataSource = report.FindDataSource(dataSourceName)
                ?? throw new ServerReportException($"报表中不存在数据源：{dataSourceName}");
            return namedDataSource;
        }

        if (report.DataSources.Count == 1)
        {
            return report.DataSources[0];
        }

        if (report.DataSources.Count == 0)
        {
            ReportDataSource dataSource = new()
            {
                Name = "Items",
                Kind = ReportDataSourceKind.Json,
            };
            report.DataSources.Add(dataSource);
            return dataSource;
        }

        throw new ServerReportException("报表包含多个数据源，必须指定 DataSourceName。");
    }

    private async Task<ReportExecutionContext> ResolveDataAsync(ReportDocument report, ServerReportRenderRequest request, CancellationToken cancellationToken)
    {
        ReportParameterBag parameters = ReportParameterBag.FromDefinitions(report.Parameters);

        if (request.Parameters is null) throw new ServerReportException("参数集合不能为 null。");
        foreach (KeyValuePair<string, string?> parameter in request.Parameters)
        {
            if (string.IsNullOrWhiteSpace(parameter.Key)) throw new ServerReportException("报表参数名称不能为空。");
            parameters.Set(parameter.Key, parameter.Value);
        }

        ReportDataResolveOptions options = new()
        {
            Parameters = parameters,
        };
        if (request.DataSources is { } sources) InlineReportData.Bind(report, sources, options, cancellationToken);
        else ApplyRuntimeJsonData(report, request, options);
        return await _dataService.ResolveAsync(report, options, cancellationToken).ConfigureAwait(false);
    }

    private object? EvaluateExpression(string expression, ReportExecutionContext context)
    {
        return _expressionEvaluator.Evaluate(expression, new ExpressionEvaluationOptions
        {
            ExecutionContext = context,
        });
    }
}
