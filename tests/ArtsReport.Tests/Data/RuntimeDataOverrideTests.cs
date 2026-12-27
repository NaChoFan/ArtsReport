using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Data;

/// <summary>宿主显式数据优先于模板连接配置，不应偷偷查询原数据库或读取模板文件。</summary>
public sealed class RuntimeDataOverrideTests
{
    /// <summary>对象/JSON可覆盖三种源定义，模板与查询不被改写，SQL连接工厂不得执行。</summary>
    [Theory]
    [InlineData(ReportDataSourceKind.Object, false)]
    [InlineData(ReportDataSourceKind.Json, false)]
    [InlineData(ReportDataSourceKind.Sql, false)]
    [InlineData(ReportDataSourceKind.Object, true)]
    [InlineData(ReportDataSourceKind.Json, true)]
    [InlineData(ReportDataSourceKind.Sql, true)]
    public async Task ExplicitBindingOverridesTemplateKind(ReportDataSourceKind kind, bool json)
    {
        string query = kind == ReportDataSourceKind.Json ? "rows" : "SELECT Name FROM Orders";
        ReportDataSource source = new() { Name = "Orders", Kind = kind, Query = query, Source = "must-not-be-read", ConnectionName = "Disabled" };
        ReportDocument report = new() { DataSources = [source], DataConnections = [new() { Name = "Disabled", Enabled = false }] };
        int connections = 0;
        ReportDataResolveOptions options = new() { CreateDbConnection = _ => { connections++; throw new InvalidOperationException("不应连接数据库。"); } };
        if (json) options.InlineJsonSources["Orders"] = kind == ReportDataSourceKind.Json ? "{\"rows\":[{\"Name\":\"运行时\"}]}" : "[{\"Name\":\"运行时\"}]";
        else options.SetObjectSource("Orders", new[] { "运行时" }, name => new Dictionary<string, object?> { ["Name"] = name });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report, options);
        Assert.Equal("运行时", Assert.Single(Assert.Single(context.Tables).Rows).Get("Name"));
        Assert.Equal(0, connections); Assert.Equal(kind, source.Kind); Assert.Equal(query, source.Query); Assert.Equal("must-not-be-read", source.Source);
    }

    /// <summary>低层同时绑定两种来源必须明确失败，不能暗中选择数据。</summary>
    [Fact]
    public async Task ConflictingRuntimeBindingsAreRejected()
    {
        ReportDataResolveOptions options = new(); options.InlineJsonSources["Orders"] = "[]";
        options.SetObjectSource("Orders", Array.Empty<string>(), _ => new Dictionary<string, object?>());
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(
            new() { DataSources = [new() { Name = "Orders", Kind = ReportDataSourceKind.Object }] }, options));
        Assert.Contains("Orders", error.Message);
    }

    /// <summary>宿主绑定不自动启用被模板禁用的数据源，也不创建SQL连接。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ExplicitBindingsDoNotEnableDisabledSources(bool json)
    {
        ReportDataResolveOptions options = new() { CreateDbConnection = _ => throw new InvalidOperationException("禁用源不得连接。") };
        if (json) options.InlineJsonSources["Orders"] = "[]";
        else options.SetObjectSource("Orders", Array.Empty<string>(), _ => new Dictionary<string, object?>());
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(new()
        {
            DataSources = [new() { Name = "Orders", Kind = ReportDataSourceKind.Sql, Enabled = false }],
        }, options);
        Assert.Empty(context.Tables);
    }
}
