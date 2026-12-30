using System.Net;
using ArtsReport.Data.Database;
using ArtsReport.Data.Greenplum;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.State.Queries;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Data;

/// <summary>核验多方言与离线可视查询构造、宿主驱动选择、参数条件、排序、预检及单次撤销。</summary>
public sealed class GreenplumDesignerTests
{
    /// <summary>宿主提供驱动子集时，构造器仅展示宿主驱动并按所选方言生成参数化 SQL；未注册驱动时给出清晰提示。</summary>
    [Fact]
    public async Task SqlQueryBuilderEditorUsesHostProvidersAndMultipleDialects()
    {
        DatabaseProviderRegistry registry = new DatabaseProviderRegistry()
            .Register(new ArtsReport.Data.Providers.SqlServerProviderFactory())
            .Register(new ArtsReport.Data.Providers.PostgreSqlProviderFactory());
        DatabaseActionDispatcher dispatcher = new(new DatabaseMetadataService(registry));

        DesignerState state = new()
        {
            DatabaseProxyInvoker = (action, payload, ct) => dispatcher.DispatchJsonAsync(action, payload, ct),
        };
        await state.RefreshHostDatabaseProvidersAsync();

        using var services = new ServiceCollection().AddLogging().AddSingleton(state).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<SqlQueryBuilderEditor>()).ToHtmlString()));

        Assert.Contains("集成系统已提供 2 个驱动", html);
        Assert.Contains("SQL Server（MsSqlDataConnection）", html);
        Assert.Contains("PostgreSQL（PostgresDataConnection）", html);
        Assert.DoesNotContain("MySqlDataConnection", html);
        Assert.DoesNotContain("OracleDataConnection", html);
        Assert.DoesNotContain("Greenplum 查询构造器", html);
        Assert.Contains("SELECT TOP (100) [id], [buyer] FROM [dbo].[orders]", html);
        Assert.DoesNotContain("密码", html);
        Assert.DoesNotContain("type=\"password\"", html);

        // 宿主未提供任何驱动时，应明确提示而不是写死默认驱动。
        DesignerState emptyHostState = new()
        {
            DatabaseProxyInvoker = (action, payload, ct) =>
                new DatabaseActionDispatcher(new DatabaseMetadataService(new DatabaseProviderRegistry())).DispatchJsonAsync(action, payload, ct),
        };
        await emptyHostState.RefreshHostDatabaseProvidersAsync();
        using var emptyServices = new ServiceCollection().AddLogging().AddSingleton(emptyHostState).BuildServiceProvider();
        await using var emptyRenderer = new HtmlRenderer(emptyServices, emptyServices.GetRequiredService<ILoggerFactory>());
        var emptyHtml = await emptyRenderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await emptyRenderer.RenderComponentAsync<SqlQueryBuilderEditor>()).ToHtmlString()));
        Assert.Contains("当前集成系统未注册可用数据库驱动", emptyHtml);
        Assert.Contains("暂无集成系统提供的驱动", emptyHtml);
    }

    /// <summary>验证多方言查询草稿生成参数化 SQL、复用已有连接以及原子撤销重做。</summary>
    [Fact]
    public async Task SqlQueryDraftSupportsDialectsAndAtomicCommit()
    {
        SqlQueryDraft pgDraft = new() { Connection = "PgDb", Source = "PgOrders", Schema = "public", Table = "orders", OrderBy = "id", Descending = true, Limit = 20 };
        pgDraft.ApplyProvider(new DatabaseProviderInfo("PostgresDataConnection", "PostgreSQL", DatabaseProviderKind.PostgreSql, 5432, "Host=127.0.0.1;"));
        pgDraft.Columns[1].Selected = false;
        pgDraft.Columns[1].Comparison = GreenplumComparison.Equal;
        pgDraft.Columns[1].Parameter = "Buyer";

        SqlQueryPlan pgPlan = Assert.IsType<SqlQueryPlan>(pgDraft.Build(out string pgError));
        Assert.Empty(pgError);
        Assert.Equal("SELECT \"id\" FROM \"public\".\"orders\" WHERE \"buyer\" = @p0 ORDER BY \"id\" DESC LIMIT 20", pgPlan.CommandText);

        DesignerState state = new();
        int initialConnections = state.Report.DataConnections.Count;
        int initialSources = state.Report.DataSources.Count;
        Assert.Empty(state.AddSqlQuery(pgPlan));
        Assert.Equal(initialConnections + 1, state.Report.DataConnections.Count);
        Assert.Equal(initialSources + 1, state.Report.DataSources.Count);
        Assert.Empty(state.Report.DataConnections[^1].ConnectionString);
        await state.UndoAsync();
        Assert.Equal(initialConnections, state.Report.DataConnections.Count);
        Assert.Equal(initialSources, state.Report.DataSources.Count);
        await state.RedoAsync();

        // 复用已有连接时不再重复创建连接节点。
        SqlQueryDraft reuseDraft = new()
        {
            Connection = pgPlan.ConnectionName,
            ReuseExistingConnection = true,
            Source = "OracleOrders",
            Schema = "APP",
            Table = "orders",
            Limit = 10,
        };
        reuseDraft.ApplyProvider(new DatabaseProviderInfo("OracleDataConnection", "Oracle", DatabaseProviderKind.Oracle, 1521, "Data Source=127.0.0.1:1521/ORCL;"));
        reuseDraft.Columns[0].Comparison = GreenplumComparison.GreaterThan;
        reuseDraft.Columns[0].Parameter = "MinId";
        SqlQueryPlan reusePlan = Assert.IsType<SqlQueryPlan>(reuseDraft.Build(out _));
        Assert.Equal("SELECT \"id\", \"buyer\" FROM \"APP\".\"orders\" WHERE \"id\" > :p0 FETCH FIRST 10 ROWS ONLY", reusePlan.CommandText);
        Assert.Empty(state.AddSqlQuery(reusePlan));
        Assert.Equal(initialConnections + 1, state.Report.DataConnections.Count);
        Assert.Equal(initialSources + 2, state.Report.DataSources.Count);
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
