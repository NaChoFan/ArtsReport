using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Tests.Data;

/// <summary>临时预览数据只消费宿主显式JSON，覆盖所有启用源，失败不得回退SQL/文件或泄漏原值。</summary>
public sealed class ReportPreviewDataTests
{
    private static ReportDocument Report()
    {
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Source = "不得连接", Query = "不得执行",
            Fields = [new() { Name = "Amount", DataType = "Decimal" }, new() { Name = "Name" }] });
        report.Parameters.Add(new() { Name = "Criteria", Parameters = [new() { Name = "Year", DataType = "Int32", DefaultValue = "2000" }] });
        return report;
    }

    /// <summary>正式JSON读取保持精确金额与参数类型；跨种类不沿用SQL，不修改模板源。</summary>
    [Fact]
    public async Task ExplicitJsonAndTypedParametersReplaceSqlWithoutChangingTemplate()
    {
        var report = Report();
        var data = ReportPreviewData.Parse(report, """{"version":1,"dataSources":{"Rows":[{"Amount":12345678901234567890.1234,"Name":"示例"}]},"parameters":{"Criteria.Year":2026}}""");
        var context = await data.ResolveAsync(report);
        Assert.True(context.TryGetTable("Rows", out var table));
        Assert.Equal(12345678901234567890.1234m, Assert.IsType<decimal>(table!.Rows[0].Get("Amount")));
        Assert.Equal(2026, Assert.IsType<int>(context.Parameters.Get("Criteria.Year")));
        Assert.Equal(ReportDataSourceKind.Sql, report.DataSources[0].Kind);
        Assert.Equal("不得执行", report.DataSources[0].Query);
        Assert.Equal("2000", report.Parameters[0].Parameters[0].DefaultValue);
    }

    /// <summary>已声明JSON Query从显式正文选取；空数组不是未提供源，原文件路径不被读取。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JsonQueryAndEmptyRowsRemainExplicit(bool empty)
    {
        var report = Report();
        report.DataSources[0].Kind = ReportDataSourceKind.Json;
        report.DataSources[0].Source = "C:/not-a-preview-source.json";
        report.DataSources[0].Query = "payload.rows";
        string rows = empty ? "[]" : "[{\"Amount\":1.25}]";
        var data = ReportPreviewData.Parse(report, "{\"version\":1,\"dataSources\":{\"Rows\":{\"payload\":{\"rows\":" + rows + "}}}}");
        var context = await data.ResolveAsync(report);
        Assert.True(context.TryGetTable("Rows", out var table));
        Assert.Equal(empty ? 0 : 1, table!.Rows.Count);
        if (!empty) Assert.Equal(1.25m, table.Rows[0].Get("Amount"));
    }

    /// <summary>每次生成独立行/参数上下文；调用方不能从只读属性移除绑定以触发外部来源。</summary>
    [Fact]
    public async Task SnapshotAndResolvedRowsAreIsolated()
    {
        var report = Report();
        var data = ReportPreviewData.Parse(report, """{"version":1,"dataSources":{"Rows":[{"Amount":2.5}]},"parameters":{"Criteria.Year":2026}}""");
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)data.DataSources).Clear());
        var first = await data.ResolveAsync(report);
        first.TryGetTable("Rows", out var rows);
        rows!.Rows[0].Set("Amount", 999m);
        first.Parameters.Set("Criteria.Year", 1);
        var second = await data.ResolveAsync(report);
        second.TryGetTable("Rows", out var secondRows);
        Assert.Equal(2.5m, secondRows!.Rows[0].Get("Amount"));
        Assert.Equal(2026, second.Parameters.Get("Criteria.Year"));
    }

    /// <summary>新增启用源/改名后旧快照不能静默回退，必须显式重新提供数据。</summary>
    [Fact]
    public async Task ChangedBindingsFailBeforeAnyFallback()
    {
        var report = Report();
        var data = ReportPreviewData.Parse(report, """{"version":1,"dataSources":{"Rows":[]}}""");
        report.DataSources.Add(new() { Name = "OtherSql", Kind = ReportDataSourceKind.Sql, Source = "不得连接" });
        await Assert.ThrowsAsync<ReportDataSourceException>(() => data.ResolveAsync(report));
        report.DataSources.RemoveAt(1);
        report.DataSources[0].Name = "Renamed";
        await Assert.ThrowsAsync<ReportDataSourceException>(() => data.ResolveAsync(report));
    }

    /// <summary>协议、映射和标量边界严格拒绝，不把路径/URL当文件或HTTP源。</summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("{\"version\":2,\"dataSources\":{}}")]
    [InlineData("{\"version\":1.0,\"dataSources\":{}}")]
    [InlineData("{\"version\":1,\"Version\":1,\"dataSources\":{}}")]
    [InlineData("{\"version\":1,\"dataSources\":{},\"unknown\":1}")]
    [InlineData("{\"version\":1,\"dataSources\":{}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":\"C:/private.json\"}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":\"https://example.invalid\"}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":[],\"rows\":[]}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Unknown\":[]}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":[]},\"parameters\":null}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":[]},\"parameters\":{\"Unknown\":1}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":[]},\"parameters\":{\"Criteria.Year\":{}}}")]
    public void InvalidEnvelopeIsRejected(string payload) => Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.Parse(Report(), payload));

    /// <summary>正式读取器拒绝行字段重复和参数坏类型，不回退模板默认值，也不在消息输出原始业务值。</summary>
    [Theory]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":[{\"Amount\":1,\"amount\":2}]}}")]
    [InlineData("{\"version\":1,\"dataSources\":{\"Rows\":[]},\"parameters\":{\"Criteria.Year\":\"DO_NOT_LOG_VALUE\"}}")]
    public async Task InvalidValuesAreNotSilentlyAccepted(string payload)
    {
        var report = Report();
        var data = ReportPreviewData.Parse(report, payload);
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => data.ResolveAsync(report));
        Assert.DoesNotContain("DO_NOT_LOG_VALUE", error.Message);
    }

    /// <summary>null覆盖默认值，预取消透传，数据会话本身不启用禁用源。</summary>
    [Fact]
    public async Task NullAndCancellationRemainExplicit()
    {
        var report = Report();
        var data = ReportPreviewData.Parse(report, """{"version":1,"dataSources":{"Rows":[]},"parameters":{"Criteria.Year":null}}""");
        Assert.Null((await data.ResolveAsync(report)).Parameters.Get("Criteria.Year"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => data.ResolveAsync(report, new(true)));
        report.DataSources[0].Enabled = false;
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.Parse(report, """{"version":1,"dataSources":{"Rows":[]}}"""));
    }

    /// <summary>传输大小和所有嵌套数组有界，不能借JSON Query包装绕过行数上限。</summary>
    [Fact]
    public void InputLimitsCannotBeBypassedByWrapping()
    {
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.Parse(Report(), new string(' ', 1024 * 1024 + 1)));
        string many = "[" + string.Join(',', Enumerable.Repeat("{}", 1001)) + "]";
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.Parse(Report(), "{\"version\":1,\"dataSources\":{\"Rows\":{\"wrapped\":" + many + "}}}"));
    }

    /// <summary>本机显式选择的表可提供完整明细，宿主、子数组和整个输入大小上限保持原约束。</summary>
    [Fact]
    public void OnlyLocalTopLevelRecordsCanUseExpandedCapacity()
    {
        static string Body(int count, bool wrap = false)
        {
            string array = "[" + string.Join(',', Enumerable.Repeat("{}", count)) + "]";
            string value = wrap ? "{\"nested\":" + array + "}" : array;
            return "{\"version\":1,\"dataSources\":{\"Rows\":" + value + "}}";
        }
        Assert.Single(ReportPreviewData.ParseLocalFile(Report(), Body(4096)).DataSources);
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.Parse(Report(), Body(1001)));
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.ParseLocalFile(Report(), Body(4097)));
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.ParseLocalFile(Report(), Body(1001, true)));
        Assert.Throws<ReportDataSourceException>(() => ReportPreviewData.ParseLocalFile(Report(), new string(' ', 1048577)));
    }
}
