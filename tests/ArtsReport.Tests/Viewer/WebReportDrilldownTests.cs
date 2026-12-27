using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Viewer.Web;
using ArtsReport.Viewer.Web.Navigation;

namespace ArtsReport.Tests.Viewer;

/// <summary>使用正式布局、查看器和宿主回调验证明细授权、按行取值、原子切换及返回栈。</summary>
public sealed class WebReportDrilldownTests
{
    /// <summary>验证两个同名数据行分别登记独立命令。回退复用已准备的上级布局，先前的命令全部失效。</summary>
    /// <returns>两次点击与一次回退均完成核对的任务。</returns>
    [Fact]
    public async Task RowValuesAreFrozenAndCommandsExpireAfterReturn()
    {
        var source = Report("汇总", new TextObject
        {
            Name = "按钮", Text = "查看", Width = 50, Height = 8,
            Hyperlink = new() { Kind = ReportHyperlinkKind.DetailReport, DetailTarget = "approval.frx", DetailParameterName = "OrderId", Expression = "Id" },
        });
        var band = source.Pages[0].Bands[0];
        band.Kind = ReportBandKind.Data;
        band.DataSourceName = "Orders";
        var options = new WebReportPreviewOptions { EvaluateExpression = (name, context) => context.CurrentRow!.Get(name) };
        var table = new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 98761 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 98762 }),
        ]);
        options.ExecutionContext.SetTable(table);
        var detail = Report("订单", new TextObject { Width = 50, Height = 8, Expression = "OrderId" });
        detail.Parameters.Add(new() { Name = "OrderId", DataType = "Int32", DefaultValue = "88" });
        List<int> requests = [];
        var route = new WebReportDetailRoute
        {
            Source = source, Target = "approval.frx", DetailReport = detail, ParameterName = "OrderId",
            CreateOptionsAsync = (values, _) =>
            {
                requests.Add(Assert.IsType<int>(values["OrderId"]));
                return ValueTask.FromResult(DetailOptions());
            },
        };
        var session = await new WebReportPreviewService().StartDrilldownAsync(source, options, [route]);
        string[] commands = Commands(session.Current);
        Assert.Equal(2, commands.Length);
        Assert.Empty(requests);
        Assert.DoesNotContain("approval.frx", session.Current.Html);
        Assert.DoesNotContain("value=\"98761\"", session.Current.Html);
        table.Rows.Clear();
        var first = await session.NavigateAsync(commands[0]);
        Assert.Contains("值=98761", first.Html);
        Assert.Contains("id=\"ar-back\"", first.Html);
        Assert.Equal(1, session.Depth);
        var original = await session.BackAsync();
        Assert.Equal(0, session.Depth);
        Assert.Equal(2, Commands(original).Length);
        await Assert.ThrowsAsync<ArgumentException>(() => session.NavigateAsync(commands[1]));
        await Assert.ThrowsAsync<ArgumentException>(() => session.NavigateAsync("../../elsewhere.frx"));
        Assert.Same(original, session.Current);
        Assert.Contains("值=98762", (await session.NavigateAsync(Commands(original)[1])).Html);
        Assert.Equal(new[] { 98761, 98762 }, requests);
        Assert.Equal("88", detail.FindParameter("OrderId")!.DefaultValue);
        Assert.False(options.ExecutionContext.Parameters.TryGet("OrderId", out _));
    }

    /// <summary>同模板隐藏页经授权后单独准备，支持父参数拆分和二级明细，返回时恢复来源物理页。</summary>
    /// <returns>依次进入两层、返回两层并确认原模板未变的任务。</returns>
    [Fact]
    public async Task HiddenPageBindsNestedParametersAndRestoresSourcePage()
    {
        var root = Report("首屏", new TextObject { Text = "首页", Width = 50, Height = 8 });
        root.Parameters.Add(new ReportParameter
        {
            Name = "Key", Parameters = [new() { Name = "Id", DataType = "Int32" }, new() { Name = "Name" }],
        });
        root.Pages.Add(Report("第二页", Link(ReportHyperlinkKind.DetailPage, "明细页", "Key", "18;甲&乙")).Pages[0]);
        var page = Report("明细页",
            new TextObject { Width = 50, Height = 8, Expression = "Key.Name" },
            Link(ReportHyperlinkKind.DetailReport, "invoice", null, "")).Pages[0];
        page.Visible = false;
        root.Pages.Add(page);
        var final = Report("票据", new TextObject { Text = "票据正文", Width = 50, Height = 8 });
        var session = await new WebReportPreviewService().StartDrilldownAsync(root, new(),
        [
            new WebReportDetailRoute
            {
                Source = root, Target = "明细页", ParameterName = "Key", ValuesSeparator = ";",
                CreateOptionsAsync = (values, _) =>
                {
                    Assert.Equal(18, Assert.IsType<int>(values["Key.Id"]));
                    Assert.Equal("甲&乙", values["Key.Name"]);
                    return ValueTask.FromResult(DetailOptions());
                },
            },
            new WebReportDetailRoute
            {
                Source = root, Target = "invoice", DetailReport = final,
                CreateOptionsAsync = (values, _) =>
                {
                    Assert.Empty(values);
                    return ValueTask.FromResult(DetailOptions());
                },
            },
        ]);
        Assert.Equal(2, session.Current.PageCount);
        var second = await session.NavigateAsync(Assert.Single(Commands(session.Current)));
        Assert.Equal(1, second.PageCount);
        Assert.Contains("值=甲&amp;乙", second.Html);
        Assert.DoesNotContain("首页</div>", second.Html);
        Assert.False(page.Visible);
        var third = await session.NavigateAsync(Assert.Single(Commands(second)));
        Assert.Contains("票据正文", third.Html);
        Assert.Equal(2, session.Depth);
        Assert.Contains("值=甲&amp;乙", (await session.BackAsync()).Html);
        Assert.Contains("data-start-page=\"2\"", (await session.BackAsync()).Html);
        Assert.Equal(0, session.Depth);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.BackAsync());
    }

    /// <summary>目标、来源实例、参数名和组件可见性必须同时通过，静态预览不激活动作。</summary>
    /// <returns>确认无授权路径不会触发取数的任务。</returns>
    [Fact]
    public async Task NoImplicitFileLoadingOrUnregisteredTargets()
    {
        var concealed = Link(ReportHyperlinkKind.DetailReport, "allowed", "Key", "123");
        concealed.IsVisible = false;
        var report = Report("根",
            Link(ReportHyperlinkKind.DetailReport, "../allowed", "Key", "123"),
            Link(ReportHyperlinkKind.DetailReport, "allowed", "Other", "123"),
            Link(ReportHyperlinkKind.DetailReport, "https://example.invalid/path", null, ""),
            Link(ReportHyperlinkKind.DetailReport, "another", "Key", "1"),
            concealed);
        var detail = Report("目标");
        detail.Parameters.Add(new() { Name = "Key" });
        var service = new WebReportPreviewService();
        var session = await service.StartDrilldownAsync(report, new(),
        [
            new WebReportDetailRoute
            {
                Source = report, Target = "allowed", DetailReport = detail, ParameterName = "Key",
                CreateOptionsAsync = (_, _) => throw new InvalidOperationException("不应取数"),
            },
            new WebReportDetailRoute
            {
                Source = detail, Target = "another", DetailReport = detail, ParameterName = "Key",
                CreateOptionsAsync = (_, _) => throw new InvalidOperationException("不应取数"),
            },
        ]);
        Assert.Empty(Commands(session.Current));
        Assert.DoesNotContain("example.invalid", session.Current.Html);
        var plain = await service.PreviewAsync(report, new() { EnableInteractiveToolbar = true });
        Assert.Empty(Commands(plain));
        Assert.DoesNotContain("id=\"ar-navigation\"", plain.Html);
    }

    /// <summary>非法整数、未授权回调、取消或并发操作都不可替换当前视图或破坏返回栈。</summary>
    /// <returns>受控异步取数释放后确认唯一成功提交的任务。</returns>
    [Fact]
    public async Task FailedCanceledAndConcurrentRequestsDoNotAdvanceHistory()
    {
        var root = Report("根",
            Link(ReportHyperlinkKind.DetailReport, "orders", "Id", "bad"),
            Link(ReportHyperlinkKind.DetailReport, "orders", "Id", "1"),
            Link(ReportHyperlinkKind.DetailReport, "orders", "Id", "2"));
        var detail = Report("明细");
        detail.Parameters.Add(new() { Name = "Id", DataType = "Int32" });
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new WebReportDetailRoute
        {
            Source = root, Target = "orders", DetailReport = detail, ParameterName = "Id",
            CreateOptionsAsync = async (values, token) =>
            {
                if (Equals(1, values["Id"])) throw new UnauthorizedAccessException();
                await gate.Task.WaitAsync(token);
                return DetailOptions();
            },
        };
        var session = await new WebReportPreviewService().StartDrilldownAsync(root, new(), [route]);
        var initial = session.Current;
        var ids = Commands(initial);
        await Assert.ThrowsAsync<FormatException>(() => session.NavigateAsync(ids[0]));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.NavigateAsync(ids[1]));
        using var cancellation = new CancellationTokenSource();
        var pending = session.NavigateAsync(ids[2], cancellation.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.NavigateAsync(ids[2]));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Same(initial, session.Current);
        Assert.Equal(0, session.Depth);
        gate.SetResult();
        await session.NavigateAsync(ids[2]);
        Assert.Equal(1, session.Depth);
    }

    /// <summary>折叠功能必须显式开启，开启后输出已分页的组层级，不影响默认交互预览。</summary>
    /// <returns>核对真实数据分组生成的页面结构。</returns>
    [Fact]
    public async Task GroupFoldingAddsBandLevelsOnlyWhenRequested()
    {
        var source = Report("分组", new TextObject { Text = "订单", Width = 50, Height = 8 });
        var bands = source.Pages[0].Bands;
        bands[0].Kind = ReportBandKind.Data;
        bands[0].DataSourceName = "Orders";
        bands.Insert(0, new ReportBand { Kind = ReportBandKind.GroupHeader, Name = "Region", GroupExpression = "Id", Height = 8 });
        var service = new WebReportPreviewService();
        var options = new WebReportPreviewOptions { EnableInteractiveToolbar = true, EnableGroupFolding = true };
        options.ExecutionContext.SetTable(new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1 }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2 }),
        ]));
        var grouped = await service.PreviewAsync(source, options);
        Assert.Contains("data-ar-band=\"GroupHeader\" data-ar-level=\"0\"", grouped.Html);
        Assert.Contains("data-ar-band=\"Data\"", grouped.Html);
        Assert.Contains("id=\"ar-fold-template\"", grouped.Html);
        var plain = await service.PreviewAsync(source, new() { EnableInteractiveToolbar = true, ExecutionContext = options.ExecutionContext });
        Assert.DoesNotContain("data-ar-band=\"", plain.Html);
        Assert.DoesNotContain("id=\"ar-fold-template\"", plain.Html);
    }

    /// <summary>自引用路由最多进入十六层，达到上限时仅签发返回命令。</summary>
    /// <returns>确认上限与退栈后的明细操作恢复。</returns>
    [Fact]
    public async Task RecursiveRoutesStopAtMaximumDepthAndCanReturn()
    {
        var source = Report("递归", Link(ReportHyperlinkKind.DetailReport, "itself", null, ""));
        var route = new WebReportDetailRoute
        {
            Source = source, Target = "itself", DetailReport = source,
            CreateOptionsAsync = (_, _) => ValueTask.FromResult(DetailOptions()),
        };
        var session = await new WebReportPreviewService().StartDrilldownAsync(source, new(), [route]);
        for (int index = 0; index < 16; index++)
            await session.NavigateAsync(Assert.Single(Commands(session.Current)));
        Assert.Empty(Commands(session.Current));
        Assert.Equal(16, session.Depth);
        Assert.Single(Commands(await session.BackAsync()));
        Assert.Equal(15, session.Depth);
    }

    /// <summary>构造包含标题带的单页模板，不执行外部数据或脚本。</summary>
    /// <param name="name">模板名和页名。</param>
    /// <param name="items">按排版顺序写入的组件。</param>
    /// <returns>可继续配置参数和授权的独立模板实例。</returns>
    private static ReportDocument Report(string name, params ReportComponent[] items) => new()
    {
        Name = name,
        Pages = [new ReportPage { Name = name, Bands = [new ReportBand { Kind = ReportBandKind.ReportTitle, Components = [.. items] }] }],
    };

    /// <summary>构造带静态明细链接的文字，用于验证实际页面的命令分配。</summary>
    /// <param name="kind">明细报表或明细页。</param>
    /// <param name="target">仅作为匹配键使用的目标。</param>
    /// <param name="parameter">目标参数路径，空时无参。</param>
    /// <param name="value">准备阶段应冻结的行值。</param>
    /// <returns>支持点击的模板文字。</returns>
    private static TextObject Link(ReportHyperlinkKind kind, string target, string? parameter, string value) => new()
    {
        Text = "查看", Width = 40, Height = 8, Top = 10,
        Hyperlink = new() { Kind = kind, DetailTarget = target, DetailParameterName = parameter, Value = value },
    };

    /// <summary>创建使用当前明细参数求值的独立上下文。</summary>
    /// <returns>每次点击使用的新选项。</returns>
    private static WebReportPreviewOptions DetailOptions() => new()
    {
        EvaluateExpression = (name, context) => $"值={context.Parameters.Get(name)}",
    };

    /// <summary>按正文组件出现顺序提取命令，不把工具栏的返回标识当作明细操作。</summary>
    /// <param name="result">实际生成的交互页面。</param>
    /// <returns>只包含正文命令的序列。</returns>
    private static string[] Commands(WebReportPreviewResult result)
        => Regex.Matches(result.Html, "data-ar-detail=\"([a-f0-9]{32})\" role=\"button\"")
            .Select(match => match.Groups[1].Value).ToArray();
}
