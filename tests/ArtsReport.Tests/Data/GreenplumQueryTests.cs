using System.Data;
using System.Data.Common;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Data.Greenplum;
using ArtsReport.Serialization;
using Microsoft.Data.Sqlite;

namespace ArtsReport.Tests.Data;

/// <summary>用 FRX 和隔离的 SQLite 内存工厂核对 ADO.NET 调用契约，不访问外部数据库或业务配置。</summary>
public sealed class GreenplumQueryTests
{
    /// <summary>验证建模、FRX 嵌套连接、参数引用、行数上限、排序和命令执行，过滤内容永不进入 SQL。</summary>
    /// <returns>包含两次绑定、取数和连接关闭检查的任务。</returns>
    [Fact]
    public async Task FrxAndInjectedFactoryExecuteOnlyApprovedQuery()
    {
        var plan = Builder().Build("Orders", ["Id", "Buyer"],
        [
            new("Buyer", GreenplumComparison.Equal, "Key.Name"),
            new("Id", GreenplumComparison.GreaterThanOrEqual, "MinId"),
            new("Deleted", GreenplumComparison.IsNull),
        ], "Id", descending: true, limit: 1);
        Assert.Equal("SELECT \"Id\", \"Buyer\" FROM \"main\".\"Orders\" WHERE \"Buyer\" = @p0 AND \"Id\" >= @p1 AND \"Deleted\" IS NULL ORDER BY \"Id\" DESC LIMIT 1", plan.CommandText);
        var report = Report(plan);
        var serializer = new FrxReportTemplateSerializer();
        using var stream = new MemoryStream();
        await serializer.WriteAsync(report, stream, new ReportSaveOptions());
        stream.Position = 0;
        var connection = Assert.Single(XDocument.Load(stream).Descendants("GreenplumDataConnection"));
        Assert.True(string.IsNullOrEmpty((string?)connection.Attribute("ConnectionString")));
        Assert.NotNull(connection.Element("TableDataSource"));
        stream.Position = 0;
        var restored = await serializer.ReadAsync(stream, new ReportLoadOptions());
        Assert.Equal("Warehouse", Assert.Single(restored.DataConnections).Name);
        Assert.Equal("Warehouse", Assert.Single(restored.DataSources).ConnectionName);
        Assert.Equal("[Parameters.Key.Name]", restored.DataSources[0].Parameters[0].Expression);
        Assert.Equal("Int32", restored.DataSources[0].Parameters[1].DataType);

        // 模板及普通 SQL 的连接工厂和求值器不能改写 Greenplum 会话。
        restored.DataConnections[0].ConnectionString = "not a provider setting";
        var options = new ReportDataResolveOptions
        {
            CreateDbConnection = _ => throw new InvalidOperationException("意外调用通用工厂"),
            EvaluateParameterExpression = (_, _) => throw new InvalidOperationException("意外执行模板表达式"),
        };
        options.Parameters.Set("MinId", "2");
        options.Parameters.Set("Key.Name", "甲");
        List<DbConnection> connections = [];
        var resolver = new GreenplumDataSourceResolver(SqliteFactory.Instance, db =>
        {
            connections.Add(db);
            ConfigureMemory(db);
        }, plan);
        var service = new ReportDataService([resolver]);
        var context = await service.ResolveAsync(restored, options);
        var row = Assert.Single(Assert.Single(context.Tables).Rows);
        Assert.Equal(3L, row.Get("Id"));
        Assert.Equal("甲", row.Get("Buyer"));

        options.Parameters.Set("Key.Name", "甲' OR 1=1 --");
        Assert.Empty(Assert.Single((await service.ResolveAsync(restored, options)).Tables).Rows);
        Assert.Equal(2, connections.Count);
        Assert.All(connections, db => Assert.Equal(ConnectionState.Closed, db.State));
    }

    /// <summary>生成计划后修改模板任一执行字段，都应在创建连接前拒绝且不回退通用 SQL。</summary>
    /// <param name="mutation">需要改写的字段名。</param>
    /// <returns>执行前拒绝并验证工厂未被调用的任务。</returns>
    [Theory]
    [InlineData("provider")]
    [InlineData("query")]
    [InlineData("parameter")]
    [InlineData("type")]
    [InlineData("field")]
    [InlineData("procedure")]
    [InlineData("connection")]
    [InlineData("disabled")]
    public async Task RejectChangedTemplateBeforeFactory(string mutation)
    {
        var plan = Builder().Build("Orders", ["Id"], [new("Buyer", GreenplumComparison.Equal, "Buyer")]);
        var report = Report(plan);
        var source = report.DataSources[0];
        switch (mutation)
        {
            case "provider": report.DataConnections[0].Provider = "OtherDataConnection"; break;
            case "query": source.Query += " UNION SELECT 1"; break;
            case "parameter": source.Parameters[0].Expression = "[Parameters.Other]"; break;
            case "type": source.Parameters[0].DataType = "Int32"; break;
            case "field": source.Fields[0].Name = "Secret"; break;
            case "procedure": source.IsStoredProcedure = true; break;
            case "connection": source.ConnectionName = "NotRegistered"; break;
            case "disabled": report.DataConnections[0].Enabled = false; break;
        }
        int created = 0;
        var resolver = new GreenplumDataSourceResolver(SqliteFactory.Instance, _ => created++, plan);
        var service = new ReportDataService([resolver, new SqlDataSourceResolver()]);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(report));
        Assert.Equal(0, created);
        Assert.Equal("Id", plan.CreateDataSource().Fields[0].Name);
        Assert.Equal("[Parameters.Buyer]", plan.CreateDataSource().Parameters[0].Expression);
    }

    /// <summary>模板默认值不能为访问控制提供参数。非法值、数据库不符或取消必须在打开连接之前失败。</summary>
    /// <returns>驱动打开次数、异常信息及取消状态验证任务。</returns>
    [Fact]
    public async Task HostMustProvideTypedValuesAndExpectedDatabase()
    {
        var plan = Builder().Build("Orders", ["Id"], [new("Id", GreenplumComparison.Equal, "Id")]);
        var report = Report(plan);
        report.Parameters.Add(new() { Name = "Id", DataType = "Int32", DefaultValue = "1" });
        int opened = 0;
        var resolver = new GreenplumDataSourceResolver(SqliteFactory.Instance, db =>
        {
            db.ConnectionString = "Data Source=:memory:";
            db.StateChange += (_, e) => { if (e.CurrentState == ConnectionState.Open) opened++; };
        }, plan);
        var service = new ReportDataService([resolver]);
        var missing = await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(report));
        Assert.Contains("不存在", missing.Message);
        var options = new ReportDataResolveOptions();
        options.Parameters.Set("Id", "invalid-sensitive-value");
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => service.ResolveAsync(report, options));
        Assert.DoesNotContain("invalid-sensitive-value", error.ToString());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ResolveAsync(report, options, new CancellationToken(true)));
        Assert.Equal(0, opened);

        var other = Builder("OtherDatabase").Build("Orders", ["Id"]);
        var mismatch = new GreenplumDataSourceResolver(SqliteFactory.Instance, ConfigureMemory, other);
        var wrongDatabase = await Assert.ThrowsAsync<ReportDataSourceException>(
            () => new ReportDataService([mismatch]).ResolveAsync(Report(other)));
        Assert.Contains("数据库", wrongDatabase.Message);
    }

    /// <summary>拒绝未授权的标识符、类型、字段、比较操作、参数路径和行数；列清单在注册后不可通过原字典改变。</summary>
    [Fact]
    public void RejectUnknownColumnsTypesOperatorsAndUnboundedRows()
    {
        var columns = new Dictionary<string, string> { ["Id"] = "Int32" };
        var builder = new GreenplumQueryBuilder("Warehouse", "main", "main", "Orders", columns, 10);
        columns["Buyer"] = "String";
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["Buyer"]));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["id"]));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["Id", "Id"]));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["*"]));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["Id"], orderBy: "Id DESC"));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["Id"], [new("Id", (GreenplumComparison)99, "Id")]));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["Id"], [new("Id", GreenplumComparison.Equal, "Key..Id")]));
        Assert.Throws<ArgumentException>(() => builder.Build("Orders", ["Id"], [new("Id", GreenplumComparison.IsNull, "Id")]));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build("Orders", ["Id"], limit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build("Orders", ["Id"], limit: 11));
        Assert.Throws<ArgumentException>(() => new GreenplumQueryBuilder("Warehouse", "main", "main", "Orders; --", columns));
        Assert.Throws<ArgumentException>(() => Builder(new string('汉', 22)));
        columns["Buyer"] = "System.Object";
        Assert.Throws<ArgumentException>(() => new GreenplumQueryBuilder("Warehouse", "main", "main", "Orders", columns));
        Assert.EndsWith("LIMIT 10", builder.Build("Orders", ["Id"]).CommandText);
    }

    /// <summary>定义仅含三列的允许清单，用于验证绑定值与生成语句。</summary>
    /// <param name="database">必须匹配的数据库名，SQLite 内存驱动固定使用 main。</param>
    /// <returns>不会访问真实业务数据库的测试构造器。</returns>
    private static GreenplumQueryBuilder Builder(string database = "main") => new("Warehouse", database, "main", "Orders",
        new Dictionary<string, string> { ["Id"] = "System.Int32", ["Buyer"] = "String", ["Deleted"] = "Boolean" });

    /// <summary>根据批准的计划生成隔离的模板副本。</summary>
    /// <param name="plan">由宿主注册的查询。</param>
    /// <returns>仅含单个 SQL 源的报表。</returns>
    private static ReportDocument Report(GreenplumQuery plan) => new()
    {
        Name = "测试", DataConnections = [plan.CreateConnection()], DataSources = [plan.CreateDataSource()],
        Pages = [new ReportPage { Name = "Page1" }],
    };

    /// <summary>仅在内存连接实际打开后建立测试表。连接关闭后全部数据随之销毁。</summary>
    /// <param name="connection">测试驱动工厂新建的关闭连接。</param>
    private static void ConfigureMemory(DbConnection connection)
    {
        connection.ConnectionString = "Data Source=:memory:;Pooling=False";
        connection.StateChange += (_, change) =>
        {
            if (change.CurrentState != ConnectionState.Open) return;
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Orders (Id INTEGER, Buyer TEXT, Deleted INTEGER);
                INSERT INTO Orders VALUES (1,'甲',NULL),(2,'甲',NULL),(3,'甲',NULL),(4,'甲',1),(5,'乙',NULL);
                """;
            command.ExecuteNonQuery();
        };
    }
}
