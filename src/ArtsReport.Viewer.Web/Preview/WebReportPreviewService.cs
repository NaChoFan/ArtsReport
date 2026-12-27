using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Navigation;
using ArtsReport.Viewer.Web.Interactive;
using ArtsReport.Viewer.Web.Navigation;

namespace ArtsReport.Viewer.Web;

/// <summary>
/// 提供 Web 报表预览能力。
/// </summary>
public sealed class WebReportPreviewService
{
    private readonly IReportLayoutEngine _layoutEngine;
    private readonly IReportRenderer _htmlRenderer;

    /// <summary>
    /// 初始化 <see cref="WebReportPreviewService"/> 类的新实例。
    /// </summary>
    public WebReportPreviewService()
        : this(new ReportLayoutEngine(), new HtmlReportRenderer())
    {
    }

    /// <summary>
    /// 初始化 <see cref="WebReportPreviewService"/> 类的新实例。
    /// </summary>
    /// <param name="layoutEngine">报表布局引擎。</param>
    /// <param name="htmlRenderer">HTML 渲染器。</param>
    public WebReportPreviewService(IReportLayoutEngine layoutEngine, IReportRenderer htmlRenderer)
    {
        _layoutEngine = layoutEngine;
        _htmlRenderer = htmlRenderer;
    }

    /// <summary>
    /// 生成报表 HTML 预览。
    /// </summary>
    /// <param name="report">报表文档。</param>
    /// <param name="options">Web 预览选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>Web 预览结果。</returns>
    public async Task<WebReportPreviewResult> PreviewAsync(ReportDocument report, WebReportPreviewOptions? options = null, CancellationToken cancellationToken = default)
    {
        var document = await PrepareAsync(report, options ?? new WebReportPreviewOptions(), cancellationToken).ConfigureAwait(false);
        return await RenderAsync(document, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 处理交互查看器同页 POST 的断打预览或恢复整单请求。只使用服务端授权的模板和原始数据，
    /// 不调用打印设备，不修改模板。断打失败直接返回异常，禁止回退到整单输出。
    /// </summary>
    /// <param name="report">与用户当前视图一致的服务端报表定义。</param>
    /// <param name="options">启用交互工具栏和断打的请求级选项，包含本次授权的表、参数及导出权限。</param>
    /// <param name="fields">宿主完成身份和防伪校验后的表单，保留同名字段用于检查重复提交。</param>
    /// <param name="cancellationToken">取消排版或渲染的令牌。</param>
    /// <returns>重新排版后的预览，恢复整单时重新使用整单导出地址。</returns>
    /// <exception cref="ArgumentException">表单字段缺失、重复、超出范围或格式错误。</exception>
    /// <exception cref="InvalidOperationException">未授权断打、缺少可用主表记录或布局引擎没有应用断打。</exception>
    /// <exception cref="ReportLayoutException">没有剩余记录或纸面空间不足。</exception>
    /// <exception cref="OperationCanceledException">宿主取消了请求。</exception>
    public async Task<WebReportPreviewResult> PreviewContinuationAsync(ReportDocument report, WebReportPreviewOptions options,
        IEnumerable<KeyValuePair<string, string>> fields, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(fields);
        cancellationToken.ThrowIfCancellationRequested();
        var continuation = WebContinuationForm.Parse(report, options, fields);
        var document = await PrepareAsync(report, options, cancellationToken, continuation).ConfigureAwait(false);
        if (continuation is not null && document.Layout.Pages.FirstOrDefault()?.ContinuationTop != continuation.GetStartMillimeters())
            throw new InvalidOperationException("布局未应用指定的断打起点，已停止生成预览。");
        return await RenderAsync(document, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按宿主明确授权的目标创建独立钻取会话。会话始终使用交互预览，默认预览入口不激活明细链接。</summary>
    /// <param name="report">当前用户允许查看的根模板，整个会话使用同一个模板实例。</param>
    /// <param name="options">宿主提供的根报表选项及已授权数据。</param>
    /// <param name="routes">本用户可访问的明细路径集合，启动时检查来源、目标和接收参数。</param>
    /// <param name="cancellationToken">取消初次分页和 HTML 生成的令牌。</param>
    /// <returns>已完成根视图预览的会话。宿主需按用户和浏览器视图隔离存储。</returns>
    /// <exception cref="ArgumentException">路径配置不唯一、目标页或接收参数不存在。</exception>
    /// <exception cref="OperationCanceledException">初次准备或预览期间收到取消请求。</exception>
    public async Task<WebReportDrilldownSession> StartDrilldownAsync(ReportDocument report, WebReportPreviewOptions options,
        IEnumerable<WebReportDetailRoute> routes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(routes);
        var session = new WebReportDrilldownSession(this, routes);
        var document = await PrepareAsync(report, options, cancellationToken).ConfigureAwait(false);
        await session.OpenAsync(document, cancellationToken).ConfigureAwait(false);
        return session;
    }

    /// <summary>复用同一布局引擎冻结当前参数、行值与分页，供普通预览和明细会话调用。</summary>
    /// <param name="report">当前目标模板。</param>
    /// <param name="effectiveOptions">已由宿主确定的本次运行选项。</param>
    /// <param name="cancellationToken">分页期间传递给布局引擎的取消令牌。</param>
    /// <param name="continuation">已校验的本次断打范围。普通预览、钻取和恢复整单均传空。</param>
    /// <returns>尚未绑定浏览器命令的单次预览。</returns>
    internal async Task<WebViewerDocument> PrepareAsync(ReportDocument report, WebReportPreviewOptions effectiveOptions,
        CancellationToken cancellationToken, PrintContinuation? continuation = null)
    {
        ReportLayoutDocument layoutDocument = await _layoutEngine.LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = effectiveOptions.ExecutionContext,
            TextMeasurer = effectiveOptions.TextMeasurer,
            EvaluateExpression = effectiveOptions.EvaluateExpression,
            Continuation = continuation,
        }, cancellationToken).ConfigureAwait(false);
        return new(report, layoutDocument, effectiveOptions) { Continuation = continuation };
    }

    /// <summary>只渲染已准备的布局。返回上层时重新签发命令，旧的点击标识不能在新页面复用。</summary>
    /// <param name="document">已完成数据绑定的视图。</param>
    /// <param name="navigation">本次命令分配器，普通预览为空。</param>
    /// <param name="cancellationToken">渲染取消令牌。</param>
    /// <returns>包含本次可操作标记和统计值的 HTML。</returns>
    internal async Task<WebReportPreviewResult> RenderAsync(WebViewerDocument document, WebViewerNavigation? navigation, CancellationToken cancellationToken)
    {
        var (report, layoutDocument, effectiveOptions) = document;
        bool interactive = navigation is not null || effectiveOptions.EnableInteractiveToolbar;
        bool fold = interactive && effectiveOptions.EnableGroupFolding;
        RenderResult result = await _htmlRenderer.RenderAsync(new RenderContext
        {
            LayoutDocument = layoutDocument,
            Format = RenderFormat.Html,
            Purpose = RenderPurpose.Preview,
            Title = report.Name,
            FormatOptions = navigation is null && !fold ? null : new HtmlPreviewInteraction
            {
                DetailCommand = navigation?.Register,
                GroupLevel = fold ? CreateGroupResolver(report) : null,
            },
        }, cancellationToken).ConfigureAwait(false);

        string html = Encoding.UTF8.GetString(result.Content);
        if (interactive)
        {
            html = InteractiveWebViewerShell.Wrap(html, document, navigation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new WebReportPreviewResult(html, layoutDocument.Pages.Count, layoutDocument.Outlines.Count);
    }

    /// <summary>依照模板组头的声明顺序确定嵌套深度。不同设计页同名组头层级冲突时不猜测。</summary>
    /// <param name="report">当前视图对应的模板。</param>
    /// <returns>可供 HTML 生成阶段按带名称查询的层级解析器。</returns>
    private static Func<LayoutBand, int?> CreateGroupResolver(ReportDocument report)
    {
        var levels = report.Pages.Where(page => page.Visible)
            .SelectMany(page => page.Bands.Where(band => band.Kind == ReportBandKind.GroupHeader)
                .Select((band, index) => (band.Name, Level: index)))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Level).Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);
        return band => levels.TryGetValue(band.SourceName, out var found) && found.Length == 1 ? found[0] : null;
    }
}
