using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Data;

/// <summary>核对 SQL 试运行结果在设置窗口、宿主请求和 F5 之间始终属于同一条查询。</summary>
public sealed class SqlPreviewLifetimeTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>先试运行 A 再提取 B 的列，两张同结构表也不能共用上次预览的行。</summary>
    /// <returns>调用真实设置窗口事件并核对最终 HTML 的任务。</returns>
    [Fact]
    public async Task ExtractingColumnsOnAnotherSourceCannotRelabelPreviousRows()
    {
        var state = DatabaseProxyJsonTests.CreateOrderDesigner();
        var first = Assert.Single(state.Report.DataSources);
        first.Query = "SELECT 11 AS OrderId";
        first.Parameters.Clear();
        var second = new ReportDataSource
        {
            Name = "TestB", Kind = ReportDataSourceKind.Sql, ConnectionName = "Sales", Query = "SELECT 22 AS OrderId",
        };
        state.Report.DataSources.Add(second);
        var band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.DataSourceName = second.Name;
        band.Components.Add(new TextObject { Name = "Value", Text = "订单号=[TestB.OrderId]", Width = 80, Height = 8 });
        using var dialog = CreateDialog(state);
        await InvokeAsync(dialog, "SelectDataSource", first);
        await InvokeAsync(dialog, "PreviewSqlAsync", first);
        await InvokeAsync(dialog, "SelectDataSource", second);
        await InvokeAsync(dialog, "SyncSqlFieldsAsync", second);
        Assert.Equal("OrderId", Assert.Single(second.Fields).Name);
        await InvokeAsync(dialog, "ApplySqlPreviewToDesignerAsync", second);
        Assert.False(state.HasPreviewData);

        await InvokeAsync(dialog, "PreviewSqlAsync", second);
        await InvokeAsync(dialog, "ApplySqlPreviewToDesignerAsync", second);
        Assert.True(state.HasPreviewData, state.ErrorMessage);
        Assert.Contains("Items", state.StatusMessage);
        Assert.Contains("空表", state.StatusMessage);
        string html = System.Net.WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Contains("订单号=22", html);
        Assert.DoesNotContain("订单号=11", html);
        Assert.Contains("TestB", state.SqlPreviewSummary);
        Assert.Contains("Items", state.SqlPreviewSummary);
        state.RevokePreviewData();
        Assert.Null(state.SqlPreviewSummary);
    }

    /// <summary>查询、输入、身份或授权变化时，状态层也要拒绝旧样本，且不能覆盖当前会话。</summary>
    /// <param name="change">本次仅修改的查询条件或授权。</param>
    /// <returns>核对过期预览未发布的任务。</returns>
    [Theory]
    [InlineData("query")]
    [InlineData("restored")]
    [InlineData("connection")]
    [InlineData("parameter")]
    [InlineData("default")]
    [InlineData("replaced")]
    [InlineData("revoked")]
    [InlineData("document")]
    [InlineData("newer")]
    public async Task ApplyingAnExpiredResultIsRejected(string change)
    {
        var state = DatabaseProxyJsonTests.CreateOrderDesigner();
        var source = Assert.Single(state.Report.DataSources);
        var result = await state.PreviewSqlDataSourceAsync(source);
        switch (change)
        {
            case "query": source.Query += " LIMIT 1"; break;
            case "restored":
                string? previous = source.Query;
                state.UpdateDataSourceQuery(source, previous + " LIMIT 1");
                state.UpdateDataSourceQuery(source, previous);
                Assert.True(state.IsSqlPreviewExpired(source));
                break;
            case "connection": state.Report.DataConnections[0].ConnectionString = "Data Source=:memory:"; break;
            case "parameter": source.Parameters[0].Expression = "[Parameters.Private]"; break;
            case "default": state.Report.Parameters[0].DefaultValue = "1003"; break;
            case "replaced":
                state.Report.DataSources[0] = source = new ReportDataSource
                {
                    Name = source.Name, Kind = source.Kind, ConnectionName = source.ConnectionName,
                    Query = source.Query, Parameters = source.Parameters,
                };
                break;
            case "revoked": state.RevokePreviewData(); break;
            case "document":
                await state.OpenTemplateAsync(await state.CaptureSavePointAsync(), "other.artsreport.json");
                source = Assert.Single(state.Report.DataSources);
                break;
            case "newer": await state.PreviewSqlDataSourceAsync(source); break;
        }
        Assert.False(await state.ApplyDatabasePreviewDataAsync(source, result));
        Assert.Contains("重新试运行", state.ErrorMessage);
        Assert.False(state.HasPreviewData);
    }

    /// <summary>代理等待期间修改 SQL，迟到的字段元数据或预览行都不能写入新查询。</summary>
    /// <param name="action">设置窗口发起的查询操作。</param>
    /// <returns>模拟代理回执晚于用户操作的任务。</returns>
    [Theory]
    [InlineData("SyncSqlFieldsAsync")]
    [InlineData("PreviewSqlAsync")]
    public async Task LateResponseAfterQueryEditCannotBeUsed(string action)
    {
        var state = DatabaseProxyJsonTests.CreateOrderDesigner();
        var source = Assert.Single(state.Report.DataSources);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatch = state.DatabaseProxyInvoker!;
        state.DatabaseProxyInvoker = async (operation, body, token) =>
        {
            await release.Task;
            return await dispatch(operation, body, token);
        };
        using var dialog = CreateDialog(state);
        Task pending = InvokeAsync(dialog, action, source);
        Assert.False(pending.IsCompleted);
        source.Query += " LIMIT 1";
        release.SetResult();
        await pending;
        await InvokeAsync(dialog, "ApplySqlPreviewToDesignerAsync", source);
        Assert.Empty(source.Fields);
        Assert.False(state.HasPreviewData);
    }

    /// <summary>已经加载到 F5 的 SQL 数据也须核对查询定义，防止界面修改后继续看到上一个订单。</summary>
    /// <returns>校验失效样本不会参与排版的任务。</returns>
    [Fact]
    public async Task ModifiedQueryCannotPreviewPreviouslyAppliedSqlRows()
    {
        var state = DatabaseProxyJsonTests.CreateOrderDesigner();
        var source = Assert.Single(state.Report.DataSources);
        var trial = await state.PreviewSqlDataSourceAsync(source);
        Assert.True(await state.ApplyDatabasePreviewDataAsync(source, trial));
        state.Report.Parameters[0].DefaultValue = "1004";
        Assert.Empty(await state.PreviewHtmlAsync());
        Assert.Contains("重新试运行", state.ErrorMessage);
    }

    /// <summary>注入生产设计器状态，直接触发事件，无需浏览器和 JS 宿主。</summary>
    /// <param name="state">测试当前文档和 SQLite 代理。</param>
    /// <returns>由用例负责释放的设置窗口。</returns>
    private static ReportSettingsDialog CreateDialog(DesignerState state)
    {
        var dialog = new ReportSettingsDialog();
        typeof(ReportSettingsDialog).GetProperty("State", Members)!.SetValue(dialog, state);
        return dialog;
    }

    /// <summary>模拟设置窗口的同步选择和异步数据库操作，保留实际的请求等待时序。</summary>
    /// <param name="dialog">当前测试的设置窗口。</param>
    /// <param name="method">事件处理方法名。</param>
    /// <param name="source">用户正在操作的数据源。</param>
    /// <returns>事件的原任务，选择事件以同步完成处理。</returns>
    private static Task InvokeAsync(ReportSettingsDialog dialog, string method, ReportDataSource source) =>
        (Task?)typeof(ReportSettingsDialog).GetMethod(method, Members)!.Invoke(dialog, [source]) ?? Task.CompletedTask;
}
