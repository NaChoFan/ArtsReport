using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Viewer.Web.Interactive;

namespace ArtsReport.Viewer.Web.Navigation;

/// <summary>
/// 宿主按用户和视图持有的明细会话。当前视图只接受本次生成的命令，最多保留十六层上级布局。
/// 目标来自宿主显式注册的内存对象，浏览器不能指定模板位置、参数名或参数值。
/// </summary>
public sealed class WebReportDrilldownSession
{
    private const int MaximumDepth = 16;
    private readonly WebReportPreviewService _service;
    private readonly Dictionary<(ReportDocument Source, ReportHyperlinkKind Kind, string Target), WebReportDetailRoute> _routes = [];
    private readonly Stack<(WebViewerDocument View, ReportDocument Owner, int Page)> _history = [];
    private Dictionary<string, (WebReportDetailRoute Route, string Value, int Page)> _commands = [];
    private WebViewerDocument _view = null!;
    private ReportDocument _owner = null!;
    private string? _back;
    private int _busy;

    /// <summary>验证本会话允许访问的来源和目标。注册时不读取任何明细记录。</summary>
    /// <param name="service">创建本会话的布局及渲染服务。</param>
    /// <param name="routes">宿主为当前访问者授权的路由。</param>
    /// <exception cref="ArgumentException">路由重复、参数未定义或同模板的目标页面无法唯一确定。</exception>
    internal WebReportDrilldownSession(WebReportPreviewService service, IEnumerable<WebReportDetailRoute> routes)
    {
        _service = service;
        foreach (var route in routes)
        {
            ArgumentNullException.ThrowIfNull(route);
            ArgumentNullException.ThrowIfNull(route.Source);
            ArgumentNullException.ThrowIfNull(route.CreateOptionsAsync);
            ArgumentException.ThrowIfNullOrWhiteSpace(route.Target);
            var kind = route.DetailReport is null ? ReportHyperlinkKind.DetailPage : ReportHyperlinkKind.DetailReport;
            if (!_routes.TryAdd((route.Source, kind, route.Target), route))
                throw new ArgumentException("同一来源模板的明细目标不能重复注册。", nameof(routes));
            if (route.DetailReport is null) _ = ResolvePage(route);
            if (!string.IsNullOrEmpty(route.ParameterName)) _ = ResolveParameter(route);
            else if (route.ValuesSeparator is not null) throw new ArgumentException("多值明细链接需要指定父参数。", nameof(routes));
        }
    }

    /// <summary>获取已提交的当前预览。失败、取消或并发拒绝均不替换最后成功的结果。</summary>
    public WebReportPreviewResult Current { get; private set; } = null!;

    /// <summary>获取当前可逐级返回的上级报表层数，零表示根视图。</summary>
    public int Depth => _history.Count;

    /// <summary>将已准备好的根视图绑定到本会话，只有初次渲染成功才向宿主交付会话。</summary>
    /// <param name="document">已按当前用户数据准备的根报表。</param>
    /// <param name="token">初次渲染的取消令牌。</param>
    /// <returns>根视图及命令表均已就绪的任务。</returns>
    internal Task OpenAsync(WebViewerDocument document, CancellationToken token)
        => DisplayAsync((document, document.Report, 1), 0, token);

    /// <summary>执行当前视图的明细或返回命令。值来自本次布局，浏览器仅提交不透明的 ar-command 字段。</summary>
    /// <param name="command">宿主校验登录身份、视图归属和表单防伪后提供的单个命令。</param>
    /// <param name="cancellationToken">取消取数、排版或渲染。成功提交前取消不会推进返回栈。</param>
    /// <returns>已完成渲染且重新分配导航标识的下一份 HTML。</returns>
    /// <exception cref="ArgumentException">命令为空、已过期或不属于本视图。</exception>
    /// <exception cref="InvalidOperationException">已有命令正在执行或宿主没有提供独立的运行上下文。</exception>
    /// <exception cref="FormatException">明细参数不符合目标类型或多值参数项数不正确。</exception>
    /// <exception cref="OperationCanceledException">调用方取消了转换过程。</exception>
    public async Task<WebReportPreviewResult> NavigateAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0) throw new InvalidOperationException("当前预览正在切换，请等待本次操作完成。");
        try
        {
            if (command == _back)
            {
                await DisplayAsync(_history.Peek(), Depth - 1, cancellationToken).ConfigureAwait(false);
                _history.Pop();
            }
            else
            {
                if (!_commands.TryGetValue(command, out var action))
                    throw new ArgumentException("预览命令已失效或不属于当前视图。", nameof(command));

                var previous = (_view, _owner, action.Page);
                var target = await PrepareDetailAsync(action.Route, action.Value, cancellationToken).ConfigureAwait(false);
                await DisplayAsync((target, action.Route.DetailReport ?? action.Route.Source, 1), Depth + 1, cancellationToken).ConfigureAwait(false);
                _history.Push(previous);
            }
            return Current;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>宿主主动返回上一层已准备的报表，不重新执行取数回调。</summary>
    /// <param name="cancellationToken">重新生成上级交互页面时的取消令牌。</param>
    /// <returns>上级报表的预览，默认定位到上次点击的物理页。</returns>
    /// <exception cref="InvalidOperationException">当前已在根视图，或存在其他正在执行的命令。</exception>
    public Task<WebReportPreviewResult> BackAsync(CancellationToken cancellationToken = default)
        => NavigateAsync(_back ?? throw new InvalidOperationException("已经位于根报表。"), cancellationToken);

    /// <summary>先在局部命令表中渲染候选视图。只有完整 HTML 成功生成后才淘汰旧视图及其操作标识。</summary>
    /// <param name="target">候选排版、所属模板和恢复页码。</param>
    /// <param name="depth">成功后应有的栈深度，达到上限时仅允许返回。</param>
    /// <param name="token">渲染期间检查的取消令牌。</param>
    /// <returns>当前可用预览和导航信息全部切换完成的任务。</returns>
    private async Task DisplayAsync((WebViewerDocument View, ReportDocument Owner, int Page) target, int depth, CancellationToken token)
    {
        var pending = new Dictionary<string, (WebReportDetailRoute Route, string Value, int Page)>(StringComparer.Ordinal);
        string? back = depth == 0 ? null : Guid.NewGuid().ToString("N");
        // 分配器只由渲染器对通过可见性筛选的组件调用。授权来源必须是当前模板实例。
        var navigation = new WebViewerNavigation(target.Page, back, (page, component) =>
        {
            if (depth >= MaximumDepth || component.DetailTarget is not { Length: > 0 } name ||
                !_routes.TryGetValue((target.Owner, component.HyperlinkKind, name), out var route) ||
                !string.Equals(route.ParameterName ?? "", component.DetailParameterName ?? "", StringComparison.OrdinalIgnoreCase))
                return null;
            string key = Guid.NewGuid().ToString("N");
            pending.Add(key, (route, component.HyperlinkValue ?? "", page));
            return key;
        });
        var result = await _service.RenderAsync(target.View, navigation, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        _commands = pending;
        _back = back;
        _view = target.View;
        _owner = target.Owner;
        Current = result;
    }

    /// <summary>先转换冻结值，再由授权回调提供独立上下文。点击值优先于目标默认值和本次宿主初始值。</summary>
    /// <param name="route">当前源与目标均通过匹配的路由。</param>
    /// <param name="value">本行已求值的链接文字。</param>
    /// <param name="token">贯穿宿主取数及子报表布局的取消令牌。</param>
    /// <returns>已准备的目标预览，不在此方法中修改导航状态。</returns>
    private async Task<WebViewerDocument> PrepareDetailAsync(WebReportDetailRoute route, string value, CancellationToken token)
    {
        var report = route.DetailReport ?? CreatePageView(route);
        var values = ParseValues(route, value);
        var options = await route.CreateOptionsAsync(values.AsReadOnly(), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (options?.ExecutionContext?.Parameters is not { } parameters ||
            ReferenceEquals(parameters, _view.Options.ExecutionContext.Parameters) ||
            _history.Any(item => ReferenceEquals(parameters, item.View.Options.ExecutionContext.Parameters)))
            throw new InvalidOperationException("请为明细预览提供独立的运行上下文和参数集合。");
        foreach (var (name, item) in values) parameters.Set(name, item);
        return await _service.PrepareAsync(report, options, token).ConfigureAwait(false);
    }

    /// <summary>按声明完整路径转换单个值，或者按宿主明确提供的分隔符绑定全部直接子参数。</summary>
    /// <param name="route">声明允许的接收参数和分隔符。</param>
    /// <param name="value">布局阶段的链接求值结果。</param>
    /// <returns>仅包含本次点击允许覆盖的参数集合。</returns>
    /// <exception cref="FormatException">多值项数不匹配，或某项无法按声明转换。</exception>
    private static Dictionary<string, object?> ParseValues(WebReportDetailRoute route, string value)
    {
        Dictionary<string, object?> result = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(route.ParameterName)) return result;
        var parameter = ResolveParameter(route);
        if (route.ValuesSeparator is null)
        {
            result.Add(route.ParameterName, WebParameterForm.ParseValue(route.ParameterName, parameter, value));
            return result;
        }

        var parts = value.Split(route.ValuesSeparator, parameter.Parameters.Count + 1, StringSplitOptions.None);
        if (parts.Length != parameter.Parameters.Count) throw new FormatException("明细链接值的项数与目标子参数数目不一致。");
        for (int index = 0; index < parts.Length; index++)
        {
            var child = parameter.Parameters[index];
            string name = $"{route.ParameterName}.{child.Name}";
            result.Add(name, WebParameterForm.ParseValue(name, child, parts[index]));
        }
        return result;
    }

    /// <summary>只按完整路径查找模板已声明的参数，禁止借链接动态创建参数。</summary>
    /// <param name="route">宿主授权的明细路径。</param>
    /// <returns>目标参数定义。</returns>
    /// <exception cref="ArgumentException">声明缺失，或多值参数没有分隔符和对应子项。</exception>
    private static ReportParameter ResolveParameter(WebReportDetailRoute route)
    {
        var parameter = (route.DetailReport ?? route.Source).FindParameter(route.ParameterName!);
        if (parameter is null || route.ValuesSeparator is not null && (route.ValuesSeparator.Length == 0 || parameter.Parameters.Count == 0))
            throw new ArgumentException("明细目标参数未声明，或分隔符与子参数配置不匹配。", nameof(route));
        return parameter;
    }

    /// <summary>在授权的原模板中确认唯一的页面名称，避免同名页面导致误开。</summary>
    /// <param name="route">仅用于同模板明细页的路由。</param>
    /// <returns>目标原始页面，只读使用。</returns>
    /// <exception cref="ArgumentException">页面不存在、大小写不一致或存在重名。</exception>
    private static ReportPage ResolvePage(WebReportDetailRoute route)
    {
        var pages = route.Source.Pages.Where(page => string.Equals(page.Name, route.Target, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (pages.Length != 1 || pages[0].Name != route.Target)
            throw new ArgumentException("明细页必须对应模板中的唯一页面名称。", nameof(route));
        return pages[0];
    }

    /// <summary>复用模板自身的单页解析，单独复制页面外壳以显示已获授权的隐藏页，不改变原模板可见性。</summary>
    /// <param name="route">已经匹配来源和目标的明细页路由。</param>
    /// <returns>仅包含目标页面的临时报表。</returns>
    private static ReportDocument CreatePageView(WebReportDetailRoute route)
    {
        var page = ResolvePage(route);
        var report = route.Source.ResolveSubreport(new SubreportObject { ReportPageName = page.Name })!;
        report.MaxPages = route.Source.MaxPages;
        report.Pages[0] = new ReportPage
        {
            Id = page.Id, Name = page.Name, Settings = page.Settings, Bands = page.Bands, Watermark = page.Watermark,
            OutlineExpression = page.OutlineExpression, TitleBeforeHeader = page.TitleBeforeHeader, Visible = true,
        };
        return report;
    }
}
