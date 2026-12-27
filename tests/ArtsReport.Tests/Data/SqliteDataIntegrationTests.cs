using System.Data;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using Microsoft.Data.Sqlite;

namespace ArtsReport.Tests.Data;

/// <summary>使用真实SQLite内存数据库执行生产SQL解析器；测试驱动不进入产品依赖，也不访问用户数据库。</summary>
public sealed class SqliteDataIntegrationTests
{
    /// <summary>真实SQLite在函数中触发取消；即使驱动完成同步执行，解析器也不能返回部分结果，并须释放连接。</summary>
    [Fact]
    public async Task CancellationDuringSqlExecutionDoesNotReturnPartialRows()
    {
        using CancellationTokenSource cancellation = new();
        SqliteConnection? connection = null;
        int calls = 0;
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "SELECT cancel_now() AS Value" };
        ReportDataResolveOptions options = new() { CreateDbConnection = _ =>
        {
            connection = new SqliteConnection("Data Source=:memory:");
            connection.CreateFunction("cancel_now", () => { calls++; cancellation.Cancel(); return 1L; });
            return connection;
        } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SqlDataSourceResolver().ResolveAsync(source, options, cancellation.Token));
        Assert.Equal(1, calls);
        Assert.NotNull(connection);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    /// <summary>宿主表达式计算取消后不能继续打开连接执行SQL，已创建的连接也必须释放。</summary>
    [Fact]
    public async Task CancellationDuringBindingPreventsSqlExecution()
    {
        using CancellationTokenSource cancellation = new();
        SqliteConnection? connection = null;
        int calls = 0;
        ReportDocument report = CreateReport("SELECT probe() AS Value", new() { Name = "@p", Expression = "host expression" });
        ReportDataResolveOptions options = new()
        {
            EvaluateParameterExpression = (_, _) => { cancellation.Cancel(); return "输入"; },
            CreateDbConnection = _ =>
            {
                connection = new SqliteConnection("Data Source=:memory:");
                connection.CreateFunction("probe", () => { calls++; return 1L; });
                return connection;
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportDataService().ResolveAsync(report, options, cancellation.Token));
        Assert.Equal(0, calls);
        Assert.NotNull(connection);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    /// <summary>SQL执行异常保留驱动错误，但不能遗留已打开连接；不把执行失败误报成空数据成功。</summary>
    [Fact]
    public async Task SqlFailureClosesRealConnection()
    {
        SqliteConnection? connection = null;
        await Assert.ThrowsAsync<SqliteException>(() => new SqlDataSourceResolver().ResolveAsync(
            new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "SELECT * FROM missing_table" },
            new() { CreateDbConnection = _ => connection = new SqliteConnection("Data Source=:memory:") }));
        Assert.NotNull(connection);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    /// <summary>三种模板保存重开后，真实驱动仍区分SQL NULL、空字符串和纯空白，不只检查DbParameter对象。</summary>
    [Theory]
    [InlineData("json", null)] [InlineData("json", "")] [InlineData("json", "  ")]
    [InlineData("xml", null)] [InlineData("xml", "")] [InlineData("xml", "  ")]
    [InlineData("frx", null)] [InlineData("frx", "")] [InlineData("frx", "  ")]
    public async Task DefaultValueRoundTripExecutesWithRealNullSemantics(string format, string? value)
    {
        ReportDocument report = CreateReport("SELECT @p AS Value, typeof(@p) AS Kind, length(@p) AS Length",
            new() { Name = "@p", DefaultValue = value });
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using MemoryStream saved = new();
        await templates.SaveAsync(saved, "sqlite." + format, report);
        saved.Position = 0;
        report = await templates.LoadAsync(saved, "sqlite." + format);
        ReportDataRow row = await ExecuteAsync(report);
        Assert.Equal(value, row.Get("Value"));
        Assert.Equal(value is null ? "null" : "text", row.Get("Kind"));
        Assert.Equal(value is null ? null : (object)(long)value.Length, row.Get("Length"));
    }

    /// <summary>正长度由SQLite实际截断文本，零则保留驱动默认；不在报表内核猜测统一的MAX语义。</summary>
    [Theory]
    [InlineData(0, "中文测试")]
    [InlineData(-1, "中文测试")]
    [InlineData(3, "中文测")]
    public async Task SizeIsAppliedByRealProvider(int size, string expected)
    {
        var row = await ExecuteAsync(CreateReport("SELECT @p AS Value",
            new() { Name = "@p", DefaultValue = "中文测试", Size = size }));
        Assert.Equal(expected, row.Get("Value"));
    }

    /// <summary>输入包含SQL语句仍只作为参数值返回，不能修改命令文本或执行额外语句。</summary>
    [Fact]
    public async Task QueryParameterIsNotInterpolatedIntoSql()
    {
        const string value = "'; SELECT '注入'; --";
        var row = await ExecuteAsync(CreateReport("SELECT @p AS Value", new() { Name = "@p", DefaultValue = value }));
        Assert.Equal(value, row.Get("Value"));
    }

    /// <summary>报表参数的宿主覆盖经生产服务进入真实整数绑定，优先于查询参数默认值。</summary>
    [Fact]
    public async Task RuntimeExpressionOverrideExecutesAsInteger()
    {
        ReportDocument report = CreateReport("SELECT @p + 1 AS Value, typeof(@p) AS Kind",
            new() { Name = "@p", DataType = "Int32", Expression = "[Parameters.Amount]", DefaultValue = "1" });
        report.Parameters.Add(new() { Name = "Amount", DataType = "Int32", DefaultValue = "7" });
        ReportDataResolveOptions options = CreateOptions();
        options.Parameters.Set("Amount", 41);
        var context = await new ReportDataService().ResolveAsync(report, options);
        ReportDataRow row = Assert.Single(Assert.Single(context.Tables).Rows);
        Assert.Equal(42L, row.Get("Value"));
        Assert.Equal("integer", row.Get("Kind"));
    }

    /// <summary>SQLite不支持输出方向，必须明确失败而不是悄悄降级成输入参数。</summary>
    [Theory]
    [InlineData(ParameterDirection.Output)]
    [InlineData(ParameterDirection.InputOutput)]
    [InlineData(ParameterDirection.ReturnValue)]
    public async Task UnsupportedOutputDirectionsAreRejected(ParameterDirection direction)
    {
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ExecuteAsync(CreateReport("SELECT @p AS Value",
            new() { Name = "@p", Direction = direction, DefaultValue = "不可泄露的默认值" })));
        Assert.Contains("@p", error.Message);
        Assert.Contains("当前数据库驱动", error.Message);
        Assert.DoesNotContain("不可泄露的默认值", error.ToString());
    }

    private static ReportDocument CreateReport(string query, ReportDataParameter parameter) => new()
    {
        DataConnections = [new() { Name = "TestDb", Provider = "SQLiteDataConnection", ConnectionString = "Data Source=:memory:" }],
        DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, ConnectionName = "TestDb", Query = query, Parameters = [parameter] }]
    };

    private static ReportDataResolveOptions CreateOptions() => new() { CreateDbConnection = _ => new SqliteConnection("Data Source=:memory:") };

    private static async Task<ReportDataRow> ExecuteAsync(ReportDocument report)
    {
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report, CreateOptions());
        return Assert.Single(Assert.Single(context.Tables).Rows);
    }
}
