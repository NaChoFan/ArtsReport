using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>限页必须在分页时停止；不访问设备，保持准备生命周期和下一批数据语义。</summary>
public sealed class ReportPageLimitTests
{
    private const string Template = """
        {"name":"限页合成票","pages":[{"name":"P","settings":{"width":80,"height":80,"leftMargin":5,"rightMargin":5,"topMargin":5,"bottomMargin":5},"bands":[{"name":"D","kind":"Data","height":40,"rowCount":5,"components":[{"$type":"text","name":"T","width":60,"height":8,"text":"合成挂号"}]},{"name":"F","kind":"PageFooter","height":10,"components":[{"$type":"text","name":"N","width":60,"height":8,"text":"[PageN] / [TotalPages]"}]}]}]}
        """;

    /// <summary>三格式同一准备管线得到完整的末页页脚；限页不是取消，结束事件能消费成功结果。</summary>
    [Theory]
    [InlineData("json")] [InlineData("xml")] [InlineData("frx")]
    public async Task ThreeFormatsPublishLimitedPagesAndFinishNormally(string format)
    {
        using Report report = await Create(format);
        int starts = 0, finishes = 0;
        report.StartReport += (_, _) => starts++;
        report.FinishReport += (_, _) => { finishes++; Assert.True(report.IsPrepared); Assert.Equal(2, report.PreparedPages!.Pages.Count); };
        var limited = await report.PrepareAsync(pagesLimit: 2);
        Assert.Equal(2, limited.Pages.Count); Assert.Same(limited, report.PreparedPages);
        Assert.False(report.Aborted); Assert.Equal(1, starts); Assert.Equal(1, finishes);
        Assert.Equal(new[] { "Page 1 / 2", "Page 2 / 2" }, limited.Pages.Select(page => Text(page, "N")));
        Assert.All(limited.Pages, page => { Assert.Equal(80, page.Width); Assert.Single(page.Bands.Where(band => band.Kind == ReportBandKind.PageFooter)); });
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.Contains("合成挂号", html); Assert.Contains("2 / 2", html);
    }

    /// <summary>页上限为本次调用值，不能污染下次完整准备，旧布局也不变；上限超过实际页不补空页。</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(5)] [InlineData(20)]
    public async Task FollowingFullPreparationDoesNotInheritLimit(int limit)
    {
        using Report report = await Create();
        var limited = await report.PrepareAsync(limit);
        Assert.Equal(Math.Min(limit, 5), limited.Pages.Count);
        var full = await report.PrepareAsync();
        Assert.Equal(5, full.Pages.Count); Assert.Equal(Math.Min(limit, 5), limited.Pages.Count);
        Assert.Equal("Page 5 / 5", Text(full.Pages[4], "N"));
    }

    /// <summary>非法限额在更改准备状态前拒绝，不销毁宿主尚可消费的旧结果。</summary>
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(int.MinValue)]
    public async Task InvalidLimitPreservesExistingSnapshot(int limit)
    {
        using Report report = await Create();
        var previous = await report.PrepareAsync(1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.PrepareAsync(limit));
        Assert.Same(previous, report.PreparedPages); Assert.True(report.IsPrepared);
    }

    /// <summary>预取消仍清除旧准备结果且不读取模板布局，不把取消当作限页成功。</summary>
    [Fact]
    public async Task CancellationStillClearsPreparedState()
    {
        using Report report = await Create(); await report.PrepareAsync(1);
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareAsync(2, canceled.Token));
        Assert.False(report.IsPrepared); Assert.True(report.Aborted);
    }

    /// <summary>分页内部停止后末页之外的模板页不求值，不是生成全部页再Take。</summary>
    [Fact]
    public async Task FutureTemplatePageIsNotEvaluated()
    {
        using Report report = await Create();
        report.Document.Pages.Add(new() { Name = "Never", Bands = [new() { Name = "Late", Kind = ReportBandKind.ReportTitle, Components = [new TextObject { Name = "Wrong", Expression = "later" }] }] });
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report.Document, new() { PageLimit = 1, EvaluateExpression = (_, _) => { calls++; return "已求值"; } });
        Assert.Single(layout.Pages); Assert.True(calls > 0);
        Assert.DoesNotContain(layout.Pages.SelectMany(page => page.Bands), band => band.SourceName == "Late");
        // 删除后续页再重跑，调用次数应完全相同，不能只根据最终页数判断没有执行后续页。
        report.Document.Pages.RemoveAt(1); int withoutFuture = 0;
        await new ReportLayoutEngine().LayoutAsync(report.Document, new() { PageLimit = 1, EvaluateExpression = (_, _) => { withoutFuture++; return "已求值"; } });
        Assert.Equal(calls, withoutFuture);
    }

    /// <summary>分页准备可为检测当前带是否放得下预计算一条，但不会求值全部剩余记录。</summary>
    [Fact]
    public async Task StopsBeforeEvaluatingAllRemainingBands()
    {
        using Report report = await Create();
        report.Document.Pages[0].Bands.RemoveAt(1);
        report.Document.Pages[0].Bands[0].RowCount = 100;
        ((TextObject)report.Document.Pages[0].Bands[0].Components[0]).Expression = "value";
        int calls = 0;
        var result = await new ReportLayoutEngine().LayoutAsync(report.Document, new() { PageLimit = 1, EvaluateExpression = (_, _) => ++calls });
        Assert.Single(result.Pages); Assert.InRange(calls, 1, 3);
    }

    /// <summary>同一布局选项对象可重用；一次运行内回调修改配置不扩大已捕获页预算。</summary>
    [Fact]
    public async Task PageBudgetIsCapturedAndOptionsRemainReusable()
    {
        using Report report = await Create();
        ReportLayoutOptions options = new() { PageLimit = 1 };
        options.EvaluateExpression = (_, _) => { options.PageLimit = null; return "值"; };
        var limited = await new ReportLayoutEngine().LayoutAsync(report.Document, options);
        Assert.Single(limited.Pages);
        options.EvaluateExpression = null;
        Assert.Equal(5, (await new ReportLayoutEngine().LayoutAsync(report.Document, options)).Pages.Count);
    }

    /// <summary>底层非法限额也拒绝，不能只在外部门面检查；原上下文不被修改。</summary>
    [Theory]
    [InlineData(0)] [InlineData(-5)]
    public async Task LayoutRejectsInvalidBudget(int limit)
    {
        using Report report = await Create();
        ReportLayoutOptions options = new() { PageLimit = limit };
        options.ExecutionContext.CurrentPageNumber = 77;
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new ReportLayoutEngine().LayoutAsync(report.Document, options));
        Assert.Equal(77, options.ExecutionContext.CurrentPageNumber);
    }

    /// <summary>分页信号不吞结束事件错误，清理仍执行一次且失败不可导出。</summary>
    [Fact]
    public async Task RealErrorFromFinishIsNotSwallowed()
    {
        using Report report = await Create(); int finishes = 0;
        report.FinishReport += (_, _) => { finishes++; throw new InvalidOperationException("合成结束失败"); };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync(1));
        Assert.Equal("合成结束失败", error.Message); Assert.Equal(1, finishes); Assert.False(report.IsPrepared);
    }

    /// <summary>限页之后仍可显式追加完整批次，旧页数和原包装页码不变。</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)]
    public async Task AppendAfterLimitedPreparationUsesUnlimitedNextBatch(int limit)
    {
        using Report report = await Create();
        var first = await report.PrepareAsync(limit);
        var merged = await report.PrepareAsync(true);
        Assert.Equal(limit + 5, merged.Pages.Count); Assert.Equal(limit, first.Pages.Count);
        Assert.Equal(Enumerable.Range(1, limit + 5), merged.Pages.Select(page => page.PageNumber));
        Assert.Equal(Enumerable.Range(1, limit), first.Pages.Select(page => page.PageNumber));
    }

    /// <summary>末页页脚中触发的取消优先于内部停止信号，上下文必须恢复。</summary>
    [Fact]
    public async Task CancellationAtBudgetBoundaryIsNotSuccessfulTruncation()
    {
        using Report report = await Create(); using CancellationTokenSource canceled = new();
        ReportLayoutOptions options = new() { PageLimit = 1 };
        options.ExecutionContext.CurrentPageNumber = 77;
        options.EvaluateExpression = (_, _) => { canceled.Cancel(); return "值"; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report.Document, options, canceled.Token));
        Assert.Equal(77, options.ExecutionContext.CurrentPageNumber);
    }

    /// <summary>限页不伪装成数据查询配额；源仍完整物化，消费准备结果不再次取数。</summary>
    [Fact]
    public async Task DataResolutionRemainsFullWhilePreparedConsumptionDoesNotRequery()
    {
        using Report report = await Create(); int reads = 0;
        report.Document.DataSources.Add(new() { Name = "Items", Kind = ReportDataSourceKind.Object });
        report.Document.Pages[0].Bands[0].DataSourceName = "Items";
        report.RegisterData("Items", Enumerable.Range(1, 10), value => { reads++; return new Dictionary<string, object?> { ["Name"] = value }; });
        Assert.Single((await report.PrepareAsync(1)).Pages); Assert.Equal(10, reads);
        await report.RenderPreparedAsync(RenderFormat.Csv); Assert.Equal(10, reads);
    }

    /// <summary>表格的行/列分页同样经过物理页预算，不只处理普通DataBand。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task TablePaginationRespectsPhysicalPageBudget(bool horizontal)
    {
        using Report report = await Create();
        var band = report.Document.Pages[0].Bands[0]; band.RowCount = 1; band.Height = 10;
        TableObject table = new() { Name = "Grid", Width = 40, Height = 10, HorizontalPagination = horizontal,
            Columns = [new() { Width = 20 }, new() { Width = 20, PageBreak = horizontal }],
            Rows = [new() { Height = 10, Cells = [new() { Text = "A" }, new() { Text = "B" }] }, new() { Height = 10, PageBreak = !horizontal, Cells = [new() { Text = "C" }, new() { Text = "D" }] }] };
        band.Components = [table];
        Assert.Equal(2, (await report.PrepareAsync()).Pages.Count);
        var first = await report.PrepareAsync(1); Assert.Single(first.Pages);
        Assert.Single(first.Pages[0].Bands.Where(item => item.Kind == ReportBandKind.PageFooter));
    }

    private static string Text(ReportLayoutPage page, string name) => ((TextLayoutContent)page.Bands.SelectMany(band => band.Components).Single(component => component.SourceName == name).Content!).Text;

    private static async Task<Report> Create(string format = "json")
    {
        Report report = new();
        try
        {
            await report.LoadFromStringAsync(Template);
            if (format != "json") await report.LoadContentAsync(await report.SaveContentAsync("report." + format), "report." + format);
            return report;
        }
        catch { report.Dispose(); throw; }
    }
}
