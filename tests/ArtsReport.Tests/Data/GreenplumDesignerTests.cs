using System.Net;
using ArtsReport.Data.Greenplum;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.State.Queries;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Data;

/// <summary>核验离线可视查询构造、参数条件、排序、预检及单次撤销。</summary>
public sealed class GreenplumDesignerTests
{
    /// <summary>使用真实 Razor 渲染器检查列编辑与查询预览，无需访问任何数据库。</summary>
    /// <returns>界面渲染及初始控件检查任务。</returns>
    [Fact]
    public async Task EditorDisplaysOfflineQueryControls()
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(new DesignerState()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<GreenplumQueryEditor>()).ToHtmlString()));
        Assert.Contains("Greenplum 查询构造器", html);
        Assert.Contains("SELECT \"id\", \"buyer\" FROM \"public\".\"orders\" LIMIT 100", html);
        Assert.Contains("添加列", html);
        Assert.Contains("排序列", html);
        Assert.DoesNotContain("密码", html);
    }

    /// <summary>未选择的列仍可过滤，重复名称和非法参数应拒绝。连接与数据源在同一次撤销中移除。</summary>
    /// <returns>检查单次撤销、重做和生成的标准元数据。</returns>
    [Fact]
    public async Task QueryCommitIsAtomicAndCredentialFree()
    {
        var state = new DesignerState();
        int connections = state.Report.DataConnections.Count;
        int sources = state.Report.DataSources.Count;
        var draft = new GreenplumQueryDraft { Source = "ApprovedOrders", OrderBy = "id", Descending = true, Limit = 15 };
        draft.Columns[1].Selected = false;
        draft.Columns[1].Comparison = GreenplumComparison.Equal;
        Assert.Null(draft.Build(out var error));
        Assert.Contains("参数名", error);
        draft.Columns[1].Parameter = "BuyerName";
        var plan = Assert.IsType<GreenplumQuery>(draft.Build(out _));
        Assert.Empty(state.AddGreenplumQuery(plan));
        Assert.NotEmpty(state.AddGreenplumQuery(plan));
        Assert.Equal(connections + 1, state.Report.DataConnections.Count);
        Assert.Equal(sources + 1, state.Report.DataSources.Count);
        Assert.Empty(state.Report.DataConnections[^1].ConnectionString);
        var source = state.Report.DataSources[^1];
        Assert.Equal("SELECT \"id\" FROM \"public\".\"orders\" WHERE \"buyer\" = @p0 ORDER BY \"id\" DESC LIMIT 15", source.Query);
        Assert.Equal("[Parameters.BuyerName]", Assert.Single(source.Parameters).Expression);
        Assert.Equal("id", Assert.Single(source.Fields).Name);
        await state.UndoAsync();
        Assert.Equal(connections, state.Report.DataConnections.Count);
        Assert.Equal(sources, state.Report.DataSources.Count);
        await state.RedoAsync();
        Assert.Equal(plan.CommandText, state.Report.DataSources[^1].Query);
    }
}
