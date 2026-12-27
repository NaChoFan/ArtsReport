using ArtsReport.Tests.Fixtures;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Data;

/// <summary>
/// 包含数据解析和布局测试。
/// </summary>
public sealed class DataAndLayoutTests
{
    /// <summary>模拟驱动忽略读取取消或在关闭时触发取消，解析器仍须抛取消而不是提交空表/部分表。</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SqlCancellationAtReaderBoundaryCannotReturnSuccess(bool cancelOnRead, bool hasRows)
    {
        using CancellationTokenSource cancellation = new();
        DataTable table = CreateSqlRows();
        if (!hasRows) table.Clear();
        InMemoryDbConnection connection = new(table);
        int closed = 0;
        connection.ReaderClosed = _ => { closed++; if (!cancelOnRead) cancellation.Cancel(); };
        if (cancelOnRead) connection.BeforeRead = () => cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SqlDataSourceResolver().ResolveAsync(
            new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select" },
            new() { CreateDbConnection = _ => connection }, cancellation.Token));
        Assert.Equal(1, closed);
        Assert.True(connection.WasDisposed);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    /// <summary>FRX 保存再加载后，空字符串和纯空白到达命令时仍是字符串，只有 null 映射 DBNull。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task FrxDefaultValuesReachCommandWithoutNormalization(string? value)
    {
        var templates = new ArtsReport.Serialization.ReportTemplateService([new ArtsReport.Compatibility.FastReport.FrxReportTemplateSerializer()]);
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select @p",
            Parameters = [new() { Name = "@p", DefaultValue = value }] });
        using MemoryStream stream = new();
        await templates.SaveAsync(stream, "test.frx", report);
        stream.Position = 0;
        report = await templates.LoadAsync(stream, "test.frx");
        InMemoryDbConnection connection = new(CreateSqlRows());
        await new ReportDataService().ResolveAsync(report, new() { CreateDbConnection = _ => connection });
        Assert.Equal(value is null ? (object)DBNull.Value : value, connection.LastCommand!.Parameters[0].Value);
    }

    /// <summary>输入、空值和输出参数都保留显式小数元数据；未配置时不修改驱动默认。</summary>
    [Theory]
    [InlineData(ParameterDirection.Input, "123.456", 18, 3)]
    [InlineData(ParameterDirection.Input, null, 18, 0)]
    [InlineData(ParameterDirection.Output, null, 18, 4)]
    [InlineData(ParameterDirection.InputOutput, "12", null, null)]
    public async Task DecimalMetadataReachesCommand(ParameterDirection direction, string? value, int? precision, int? scale)
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select @p",
            Parameters = [new() { Name = "@p", DataType = "Decimal", Direction = direction, DefaultValue = value,
                Precision = (byte?)precision, Scale = (byte?)scale }] };
        await new SqlDataSourceResolver().ResolveAsync(source, new() { CreateDbConnection = _ => connection });
        DbParameter parameter = connection.LastCommand!.Parameters[0];
        Assert.Equal(DbType.Decimal, parameter.DbType);
        Assert.Equal((byte)(precision ?? 7), parameter.Precision);
        Assert.Equal((byte)(scale ?? 2), parameter.Scale);
        Assert.Equal(value is null ? (object)DBNull.Value : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), parameter.Value);
    }

    /// <summary>驱动在读取器关闭时才返回参数值；输出参数不求值输入表达式，不污染模板默认值。</summary>
    [Fact]
    public async Task OutputParametersAreCollectedAfterReaderCloses()
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        connection.ReaderClosed = command => {
            Assert.Equal(7, command.Parameters["@both"].Value);
            command.Parameters["@both"].Value = 8;
            command.Parameters["@out"].Value = "完成";
            command.Parameters["@return"].Value = 0;
            command.Parameters["@null"].Value = DBNull.Value;
        };
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "GetRows", IsStoredProcedure = true,
            Parameters = [
                new() { Name = "@both", DataType = "Int32", Direction = ParameterDirection.InputOutput, DefaultValue = "7" },
                new() { Name = "@out", Direction = ParameterDirection.Output, Size = 255, Expression = "must not execute" },
                new() { Name = "@return", DataType = "Int32", Direction = ParameterDirection.ReturnValue },
                new() { Name = "@null", Direction = ParameterDirection.Output }] };
        var table = await new SqlDataSourceResolver().ResolveAsync(source, new() { CreateDbConnection = _ => connection });
        Assert.Equal(8, table.OutputParameters["@both"]);
        Assert.Equal("完成", table.OutputParameters["@out"]);
        Assert.Equal(0, table.OutputParameters["@return"]);
        Assert.Null(table.OutputParameters["@null"]);
        Assert.Equal("7", source.Parameters[0].DefaultValue);
        Assert.Single(table.Rows);
    }

    /// <summary>FRX 整数编码、原生参数引用、连接 Provider 与超时经过统一服务到达 DbCommand。</summary>
    [Fact]
    public async Task FrxSqlServerParametersReachRuntimeCommand()
    {
        var templates = new ArtsReport.Serialization.ReportTemplateService([new ArtsReport.Compatibility.FastReport.FrxReportTemplateSerializer()]);
        var report = await templates.LoadAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-sqlserver-parameters.frx"));
        InMemoryDbConnection connection = new(CreateSqlRows());
        await new ReportDataService().ResolveAsync(report, new() { CreateDbConnection = _ => connection });
        Assert.Equal(15, connection.LastCommand!.CommandTimeout);
        Assert.Equal(2026, connection.LastCommand.Parameters[0].Value);
        Assert.Equal(DbType.Int32, connection.LastCommand.Parameters[0].DbType);
        Assert.Equal("年度报表", connection.LastCommand.Parameters[1].Value);
        Assert.Equal(DbType.String, connection.LastCommand.Parameters[1].DbType);
        Assert.Equal(255, connection.LastCommand.Parameters[1].Size);
    }

    /// <summary>相同整数只在明确 SQL Server Provider 下按 SqlDbType 解释，并保留字符串长度。</summary>
    [Theory]
    [InlineData(SqlDbType.Int, "42", DbType.Int32, typeof(int))]
    [InlineData(SqlDbType.VarChar, "hello", DbType.AnsiString, typeof(string))]
    [InlineData(SqlDbType.NVarChar, "中文", DbType.String, typeof(string))]
    [InlineData(SqlDbType.DateTimeOffset, "2026-09-17T08:00:00+08:00", DbType.DateTimeOffset, typeof(DateTimeOffset))]
    [InlineData(SqlDbType.Time, "12:30:00", DbType.Time, typeof(TimeSpan))]
    public async Task MsSqlProviderParameterCodesAreBound(SqlDbType nativeType, string value, DbType databaseType, Type valueType)
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        ReportDocument report = new();
        report.DataConnections.Add(new() { Name = "Database", Provider = "MsSqlDataConnection" });
        report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, ConnectionName = "Database", Query = "select @p",
            Parameters = [new() { Name = "@p", DataType = ((int)nativeType).ToString(), DefaultValue = value, Size = 255 }] });
        await new ReportDataService().ResolveAsync(report, new() { CreateDbConnection = _ => connection });
        var parameter = connection.LastCommand!.Parameters[0];
        Assert.Equal(databaseType, parameter.DbType);
        Assert.IsType(valueType, parameter.Value);
        Assert.Equal(255, parameter.Size);
    }

    /// <summary>未知 Provider 及 SQL Server 专属结构化类型不能猜测降级。</summary>
    [Theory]
    [InlineData("UnknownProvider", 8)]
    [InlineData("MsSqlDataConnection", 30)]
    public async Task UnknownProviderCodesFailBeforeExecution(string provider, int code)
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new SqlDataSourceResolver().ResolveAsync(
            new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select @p", Parameters = [new() { Name = "@p", DataType = code.ToString() }] },
            new() { ConnectionProvider = provider, CreateDbConnection = _ => connection }));
        Assert.False(connection.LastCommand!.Executed);
    }

    /// <summary>模板连接超时按源隔离，宿主可覆盖，未配置时保留 Provider 默认。</summary>
    [Theory]
    [InlineData(null, 12, 30)]
    [InlineData(0, 0, 0)]
    [InlineData(25, 25, 25)]
    public async Task SqlCommandTimeoutIsScoped(int? hostTimeout, int firstExpected, int secondExpected)
    {
        ReportDocument report = new();
        report.DataConnections.Add(new() { Name = "First", CommandTimeout = 12 });
        report.DataSources.Add(new() { Name = "A", Kind = ReportDataSourceKind.Sql, ConnectionName = "first", Query = "select 1" });
        report.DataSources.Add(new() { Name = "B", Kind = ReportDataSourceKind.Sql, Query = "select 2" });
        List<InMemoryDbConnection> connections = [];
        await new ReportDataService().ResolveAsync(report, new() { CommandTimeout = hostTimeout, CreateDbConnection = _ => {
            InMemoryDbConnection connection = new(CreateSqlRows()); connections.Add(connection); return connection;
        } });
        Assert.Equal(firstExpected, connections[0].LastCommand!.CommandTimeout);
        Assert.Equal(secondExpected, connections[1].LastCommand!.CommandTimeout);
    }

    /// <summary>禁用源不触发解析；启用源引用禁用连接时在创建会话前明确拒绝。</summary>
    [Fact]
    public async Task DisabledSourcesAndConnectionsCannotOpenDatabase()
    {
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Disabled", Kind = ReportDataSourceKind.Sql, Enabled = false });
        int calls = 0;
        ReportDataResolveOptions options = new() { CreateDbConnection = _ => { calls++; return new InMemoryDbConnection(CreateSqlRows()); } };
        var context = await new ReportDataService().ResolveAsync(report, options);
        Assert.False(context.TryGetTable("Disabled", out _));
        Assert.Equal(0, calls);
        report.DataConnections.Add(new() { Name = "Blocked", Enabled = false });
        report.DataSources[0].Enabled = true;
        report.DataSources[0].ConnectionName = "Blocked";
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(report, options));
        Assert.Equal(0, calls);
    }

    /// <summary>取消请求与负超时均不能先创建数据库连接。</summary>
    [Fact]
    public async Task InvalidSqlExecutionOptionsFailBeforeConnectionFactory()
    {
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select 1" };
        int calls = 0;
        ReportDataResolveOptions options = new() { CommandTimeout = -1, CreateDbConnection = _ => { calls++; return new InMemoryDbConnection(CreateSqlRows()); } };
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new SqlDataSourceResolver().ResolveAsync(source, options));
        options.CommandTimeout = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SqlDataSourceResolver().ResolveAsync(source, options, new CancellationToken(true)));
        Assert.Equal(0, calls);
    }

    /// <summary>声明类型按固定区域转换，不依赖客户端的小数点或日期格式设置。</summary>
    [Theory]
    [InlineData("Decimal", "12.5", typeof(decimal))]
    [InlineData("System.Boolean", "true", typeof(bool))]
    [InlineData("DateTime", "2026-09-17", typeof(DateTime))]
    [InlineData("Guid", "11111111-2222-3333-4444-555555555555", typeof(Guid))]
    public async Task SqlParameterLiteralTypesArePreserved(string type, string value, Type expected)
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        await new SqlDataSourceResolver().ResolveAsync(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select @p",
            Parameters = [new() { Name = "@p", DataType = type, DefaultValue = value }] }, new() { CreateDbConnection = _ => connection });
        Assert.IsType(expected, connection.LastCommand!.Parameters[0].Value);
    }

    /// <summary>复杂表达式只通过显式宿主委托求值，并收到合并后的参数上下文。</summary>
    [Fact]
    public async Task SqlParameterHostEvaluatorIsExplicit()
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        ReportDocument report = new();
        report.Parameters.Add(new() { Name = "Year", DefaultValue = "2026" });
        report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select @p",
            Parameters = [new() { Name = "@p", DataType = "Int32", Expression = "Year + 1" }] });
        await new ReportDataService().ResolveAsync(report, new() { CreateDbConnection = _ => connection,
            EvaluateParameterExpression = (expression, parameters) => {
                Assert.Equal("Year + 1", expression);
                return int.Parse((string)parameters.Get("Year")!) + 1;
            } });
        Assert.Equal(2027, connection.LastCommand!.Parameters[0].Value);
    }

    /// <summary>真实解析入口绑定声明类型、空值和默认参数，存储过程不降级为 SQL 文本。</summary>
    [Fact]
    public async Task SqlParametersUseDefaultsAndHostOverridesWithoutSqlConcatenation()
    {
        ReportDocument report = new();
        report.Parameters.Add(new() { Name = "Year", DefaultValue = "2026" });
        report.Parameters.Add(new() { Name = "Search", DefaultValue = "default" });
        report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "GetRows", IsStoredProcedure = true,
            Parameters = [new() { Name = "@year", DataType = "Int32", Expression = "[Parameters.Year]" },
                new() { Name = "@search", Expression = "[Parameters.Search]" }, new() { Name = "@missing" }] });
        InMemoryDbConnection connection = new(CreateSqlRows());
        ReportDataResolveOptions options = new() { CreateDbConnection = _ => connection };
        options.Parameters.Set("Search", "' OR 1=1 --");
        await new ReportDataService().ResolveAsync(report, options);
        var command = connection.LastCommand!;
        Assert.Equal(CommandType.StoredProcedure, command.CommandType);
        Assert.Equal("GetRows", command.CommandText);
        Assert.Equal(2026, command.Parameters[0].Value);
        Assert.Equal(DbType.Int32, command.Parameters[0].DbType);
        Assert.Equal("' OR 1=1 --", command.Parameters[1].Value);
        Assert.Equal(DBNull.Value, command.Parameters[2].Value);
        Assert.Equal(1, options.Parameters.Count);
    }

    /// <summary>缺失引用、复杂表达式及非法数字在执行数据库命令前失败，不泄露实际值。</summary>
    [Theory]
    [InlineData("[Parameters.Missing]", "String", null)]
    [InlineData("1 + 2", "Int32", null)]
    [InlineData(null, "Int32", "sensitive-invalid-value")]
    public async Task InvalidSqlParametersDoNotExecute(string? expression, string type, string? value)
    {
        InMemoryDbConnection connection = new(CreateSqlRows());
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "select 1",
            Parameters = [new() { Name = "@value", DataType = type, Expression = expression, DefaultValue = value }] };
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => new SqlDataSourceResolver().ResolveAsync(source,
            new() { CreateDbConnection = _ => connection }));
        Assert.False(connection.LastCommand!.Executed);
        Assert.DoesNotContain("sensitive-invalid-value", error.Message);
    }

    /// <summary>
    /// 验证 JSON 数据源可以驱动数据带分页布局。
    /// </summary>
    [Fact]
    public async Task JsonDataSourceCanDriveDataBandLayout()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        ReportExecutionContext executionContext = await new ReportDataService().ResolveAsync(report);
        BasicReportExpressionEvaluator evaluator = new();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = executionContext,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });

        ReportLayoutPage page = Assert.Single(layout.Pages);
        Assert.Equal(2, page.Bands.Count(band => band.Kind == ReportBandKind.Data));
        Assert.Contains(page.Bands.SelectMany(band => band.Components), component => component.Content is TextLayoutContent text && text.Text == "铅笔");
    }

    /// <summary>
    /// 验证对象数据源可以驱动数据带分页布局。
    /// </summary>
    [Fact]
    public async Task ObjectDataSourceCanDriveDataBandLayout()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Kind = ReportDataSourceKind.Object;
        report.DataSources[0].Source = string.Empty;

        ReportExecutionContext executionContext = await new ReportDataService().ResolveAsync(report, new ReportDataResolveOptions
        {
            ObjectSources =
            {
                ["Items"] = new[]
                {
                    new { Name = "对象商品", Quantity = 5, Amount = 28.5m },
                },
            },
        });

        ReportLayoutDocument layout = await LayoutReportAsync(report, executionContext);

        Assert.Contains(layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components), component => component.Content is TextLayoutContent text && text.Text == "对象商品");
    }

    /// <summary>
    /// 验证 SQL 数据源可以通过宿主提供的数据库连接解析字段。
    /// </summary>
    [Fact]
    public async Task SqlDataSourceCanResolveRowsThroughHostConnection()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Kind = ReportDataSourceKind.Sql;
        report.DataSources[0].Query = "select Name, Quantity from Items";

        ReportExecutionContext executionContext = await new ReportDataService().ResolveAsync(report, new ReportDataResolveOptions
        {
            CreateDbConnection = _ => new InMemoryDbConnection(CreateSqlRows()),
        });

        Assert.True(executionContext.TryGetTable("Items", out ReportDataTable? table));
        ReportDataRow row = Assert.Single(table!.Rows);
        Assert.Equal("SQL商品", row.Get("Name"));
        Assert.Equal(7, row.Get("Quantity"));
    }

    /// <summary>
    /// 验证 GroupHeader 和 GroupFooter 会在分组字段变化时成对输出，并携带正确数据行上下文。
    /// </summary>
    [Fact]
    public async Task LayoutCreatesGroupHeadersAndFootersWhenValueChanges()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Category\":\"文具\",\"Name\":\"铅笔\"},{\"Category\":\"文具\",\"Name\":\"钢笔\"},{\"Category\":\"食品\",\"Name\":\"饼干\"}]";
        ReportPage page = report.Pages[0];
        ReportBand dataBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        page.Bands.Insert(page.Bands.IndexOf(dataBand), new ReportBand
        {
            Name = "CategoryHeader",
            Kind = ReportBandKind.GroupHeader,
            GroupExpression = "[Fields.Category]",
            Height = 8,
            KeepTogether = true,
            Components = [new TextObject { Name = "CategoryText", Expression = "[Fields.Category]", Width = 50, Height = 6 }],
        });
        page.Bands.Insert(page.Bands.IndexOf(dataBand) + 1, new ReportBand { Name = "CategoryFooter", Kind = ReportBandKind.GroupFooter, Height = 5 });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<LayoutBand> bands = layout.Pages.SelectMany(item => item.Bands).ToList();

        Assert.Equal(2, bands.Count(band => band.Kind == ReportBandKind.GroupHeader));
        Assert.Equal(2, bands.Count(band => band.Kind == ReportBandKind.GroupFooter));
        Assert.Equal(3, bands.Count(band => band.Kind == ReportBandKind.Data));
        Assert.Contains(bands.SelectMany(band => band.Components), component => component.Content is TextLayoutContent text && text.Text == "文具");
        Assert.Contains(bands.SelectMany(band => band.Components), component => component.Content is TextLayoutContent text && text.Text == "食品");
    }
    /// <summary>
    /// 验证 KeepTogether 会将分组头和首条明细整体移动到下一页。
    /// </summary>
    [Fact]
    public async Task GroupHeaderKeepTogetherMovesHeaderAndFirstRowToNextPage()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Category\":\"文具\",\"Name\":\"铅笔\"}]";
        ReportPage page = report.Pages[0];
        page.Settings.Height = 100;
        ReportBand dataBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        page.Bands.Insert(0, new ReportBand { Name = "Filler", Kind = ReportBandKind.ReportTitle, Height = 30 });
        page.Bands.Insert(page.Bands.IndexOf(dataBand), new ReportBand
        {
            Name = "CategoryHeader",
            Kind = ReportBandKind.GroupHeader,
            GroupExpression = "Category",
            Height = 8,
            KeepTogether = true,
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);

        Assert.Equal(2, layout.Pages.Count);
        Assert.DoesNotContain(layout.Pages[0].Bands, band => band.Kind == ReportBandKind.GroupHeader);
        Assert.Contains(layout.Pages[1].Bands, band => band.Kind == ReportBandKind.GroupHeader);
        Assert.Contains(layout.Pages[1].Bands, band => band.Kind == ReportBandKind.Data);
    }

    /// <summary>
    /// 验证分组明细自然跨页时会在新页重复输出启用重复选项的分组头。
    /// </summary>
    [Fact]
    public async Task GroupHeaderRepeatsWhenDataContinuesOnNextPage()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Category\":\"文具\",\"Name\":\"铅笔\"},{\"Category\":\"文具\",\"Name\":\"钢笔\"}]";
        ReportPage page = report.Pages[0];
        page.Settings.Height = 100;
        ReportBand dataBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        page.Bands.Insert(page.Bands.IndexOf(dataBand), new ReportBand
        {
            Name = "CategoryHeader",
            Kind = ReportBandKind.GroupHeader,
            GroupExpression = "Category",
            Height = 8,
            RepeatOnEveryPage = true,
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);

        Assert.Equal(2, layout.Pages.Count);
        Assert.All(layout.Pages, item => Assert.Contains(item.Bands, band => band.Kind == ReportBandKind.GroupHeader));
        Assert.Equal(2, layout.Pages.Sum(item => item.Bands.Count(band => band.Kind == ReportBandKind.Data)));
    }

    /// <summary>
    /// 验证 StartNewPage 会从第二个分组开始主动换页，且不会在首个分组前生成空白页。
    /// </summary>
    [Fact]
    public async Task GroupHeaderCanStartEachFollowingGroupOnNewPage()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Category\":\"文具\",\"Name\":\"铅笔\"},{\"Category\":\"食品\",\"Name\":\"饼干\"}]";
        ReportPage page = report.Pages[0];
        ReportBand dataBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        page.Bands.Insert(page.Bands.IndexOf(dataBand), new ReportBand
        {
            Name = "CategoryHeader",
            Kind = ReportBandKind.GroupHeader,
            GroupExpression = "Category",
            Height = 8,
            StartNewPage = true,
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);

        Assert.Equal(2, layout.Pages.Count);
        Assert.All(layout.Pages, item => Assert.Single(item.Bands.Where(band => band.Kind == ReportBandKind.GroupHeader)));
        Assert.All(layout.Pages, item => Assert.Single(item.Bands.Where(band => band.Kind == ReportBandKind.Data)));
    }
    /// <summary>
    /// 验证多级分组尾可通过组头名称映射，不受 GroupFooter 在模板中的物理顺序影响。
    /// </summary>
    [Fact]
    public async Task MultiLevelGroupFootersUseExplicitHeaderMapping()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Region\":\"华东\",\"Category\":\"文具\",\"Name\":\"铅笔\"},{\"Region\":\"华东\",\"Category\":\"食品\",\"Name\":\"饼干\"},{\"Region\":\"华南\",\"Category\":\"饮料\",\"Name\":\"茶\"}]";
        ReportPage page = report.Pages[0];
        ReportBand dataBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        int dataIndex = page.Bands.IndexOf(dataBand);
        page.Bands.Insert(dataIndex, new ReportBand { Name = "RegionHeader", Kind = ReportBandKind.GroupHeader, GroupExpression = "Region", Height = 5 });
        page.Bands.Insert(dataIndex + 1, new ReportBand { Name = "CategoryHeader", Kind = ReportBandKind.GroupHeader, GroupExpression = "Category", Height = 5 });
        // 故意让组尾物理顺序与组头层级相反，验证显式名称映射优先于旧模板的位置回退规则。
        page.Bands.Insert(dataIndex + 3, new ReportBand { Name = "CategoryFooter", Kind = ReportBandKind.GroupFooter, GroupHeaderName = "CategoryHeader", Height = 5 });
        page.Bands.Insert(dataIndex + 4, new ReportBand { Name = "RegionFooter", Kind = ReportBandKind.GroupFooter, GroupHeaderName = "RegionHeader", Height = 5 });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<string> names = layout.Pages.SelectMany(item => item.Bands).Select(band => band.SourceName).ToList();

        Assert.Equal(2, names.Count(name => name == "RegionFooter"));
        Assert.Equal(3, names.Count(name => name == "CategoryFooter"));
        int firstCategoryFooter = names.IndexOf("CategoryFooter");
        Assert.Equal("CategoryHeader", names[firstCategoryFooter + 1]);
    }
    /// <summary>
    /// 验证数据带会先过滤再排序，并保持对应数据行用于组件表达式渲染。
    /// </summary>
    [Fact]
    public async Task DataBandCanFilterAndSortRows()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Name\":\"低值\",\"Amount\":5},{\"Name\":\"中值\",\"Amount\":20},{\"Name\":\"高值\",\"Amount\":30}]";
        ReportBand dataBand = report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        dataBand.FilterExpression = "[Fields.Amount] >= 10";
        dataBand.SortExpression = "[Fields.Amount]";
        dataBand.SortDirection = ReportSortDirection.Descending;
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<string> names = layout.Pages
            .SelectMany(page => page.Bands)
            .Where(band => band.Kind == ReportBandKind.Data)
            .Select(band => band.Components
                .Select(component => component.Content)
                .OfType<TextLayoutContent>()
                .First().Text)
            .ToList();

        Assert.Equal(["高值", "中值"], names);
    }
    /// <summary>
    /// 验证每个分组尾都使用自己的行范围计算 Sum、Count、Avg、Min 和 Max。
    /// </summary>
    [Fact]
    public async Task GroupFooterCanRenderAggregateFunctions()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Category\":\"A\",\"Name\":\"一\",\"Amount\":10},{\"Category\":\"A\",\"Name\":\"二\",\"Amount\":20},{\"Category\":\"B\",\"Name\":\"三\",\"Amount\":5}]";
        ReportPage page = report.Pages[0];
        ReportBand dataBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        int dataIndex = page.Bands.IndexOf(dataBand);
        page.Bands.Insert(dataIndex, new ReportBand { Name = "CategoryHeader", Kind = ReportBandKind.GroupHeader, GroupExpression = "Category", Height = 5 });
        page.Bands.Insert(dataIndex + 2, new ReportBand
        {
            Name = "CategoryFooter",
            Kind = ReportBandKind.GroupFooter,
            GroupHeaderName = "CategoryHeader",
            Height = 8,
            Components =
            [
                new TextObject { Name = "Sum", Expression = "[Sum(Fields.Amount)]", Width = 20, Height = 5 },
                new TextObject { Name = "Count", Expression = "[Count()]", Left = 20, Width = 20, Height = 5 },
                new TextObject { Name = "Avg", Expression = "[Avg(Fields.Amount)]", Left = 40, Width = 20, Height = 5 },
                new TextObject { Name = "Min", Expression = "[Min(Fields.Amount)]", Left = 60, Width = 20, Height = 5 },
                new TextObject { Name = "Max", Expression = "[Max(Fields.Amount)]", Left = 80, Width = 20, Height = 5 },
            ],
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<string[]> summaries = layout.Pages
            .SelectMany(item => item.Bands)
            .Where(band => band.Kind == ReportBandKind.GroupFooter)
            .Select(band => band.Components.Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray())
            .ToList();

        Assert.Equal(2, summaries.Count);
        Assert.Equal(["30", "2", "15", "10", "20"], summaries[0]);
        Assert.Equal(["5", "1", "5", "5", "5"], summaries[1]);
    }
    /// <summary>
    /// 验证 ReportSummary 使用全报表行范围，PageFooter 使用各自页面的数据行范围。
    /// </summary>
    [Fact]
    public async Task ReportAndPageSummariesUseIndependentAggregateScopes()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Name\":\"一\",\"Amount\":10},{\"Name\":\"二\",\"Amount\":20},{\"Name\":\"三\",\"Amount\":5}]";
        ReportPage page = report.Pages[0];
        page.Settings.Height = 100;
        ReportBand pageFooter = page.Bands.Single(band => band.Kind == ReportBandKind.PageFooter);
        pageFooter.Components = [new TextObject { Name = "PageSum", Expression = "[Sum(Fields.Amount)]", Width = 40, Height = 5 }];
        page.Bands.Add(new ReportBand
        {
            Name = "ReportSummary",
            Kind = ReportBandKind.ReportSummary,
            Height = 8,
            Components = [new TextObject { Name = "ReportSum", Expression = "[Sum(Fields.Amount)]", Width = 40, Height = 5 }],
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<string> pageSums = layout.Pages.Select(pageItem => pageItem.Bands
            .Single(band => band.Kind == ReportBandKind.PageFooter)
            .Components.Select(component => component.Content).OfType<TextLayoutContent>().Single().Text).ToList();
        string reportSum = layout.Pages.SelectMany(item => item.Bands)
            .Single(band => band.Kind == ReportBandKind.ReportSummary)
            .Components.Select(component => component.Content).OfType<TextLayoutContent>().Single().Text;

        Assert.Equal(["30", "5"], pageSums);
        Assert.Equal("35", reportSum);
    }
    /// <summary>
    /// 验证汇总函数第二个参数会按字段比较结果筛选参与统计的数据行。
    /// </summary>
    [Fact]
    public async Task AggregateFunctionsCanUseFieldComparisonCondition()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Name\":\"一\",\"Amount\":10,\"Approved\":true},{\"Name\":\"二\",\"Amount\":20,\"Approved\":false},{\"Name\":\"三\",\"Amount\":5,\"Approved\":true}]";
        ReportPage page = report.Pages[0];
        page.Bands.Add(new ReportBand
        {
            Name = "ConditionalSummary",
            Kind = ReportBandKind.ReportSummary,
            Height = 8,
            Components =
            [
                new TextObject { Name = "Sum", Expression = "[Sum(Fields.Amount, Fields.Approved == true)]", Width = 20, Height = 5 },
                new TextObject { Name = "Count", Expression = "[Count(Fields.Amount, Fields.Approved == true)]", Left = 20, Width = 20, Height = 5 },
                new TextObject { Name = "Avg", Expression = "[Avg(Fields.Amount, Fields.Approved == true)]", Left = 40, Width = 20, Height = 5 },
                new TextObject { Name = "Min", Expression = "[Min(Fields.Amount, Fields.Approved == true)]", Left = 60, Width = 20, Height = 5 },
                new TextObject { Name = "Max", Expression = "[Max(Fields.Amount, Fields.Approved == true)]", Left = 80, Width = 20, Height = 5 },
            ],
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        string[] values = layout.Pages.SelectMany(item => item.Bands)
            .Single(band => band.SourceName == "ConditionalSummary")
            .Components.Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();

        Assert.Equal(["15", "2", "7.5", "5", "10"], values);
    }
    /// <summary>
    /// 验证组合过滤遵守括号和逻辑优先级，多字段排序按集合顺序稳定执行。
    /// </summary>
    [Fact]
    public async Task DataBandSupportsCompositeFilterAndMultiColumnSort()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Category\":\"A\",\"Name\":\"A10\",\"Amount\":10,\"Approved\":false},{\"Category\":\"A\",\"Name\":\"A30\",\"Amount\":30,\"Approved\":true},{\"Category\":\"B\",\"Name\":\"B20\",\"Amount\":20,\"Approved\":false},{\"Category\":\"B\",\"Name\":\"B40\",\"Amount\":40,\"Approved\":true}]";
        ReportBand dataBand = report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        dataBand.FilterExpression = "(Fields.Approved == true && Fields.Amount >= 20) || Fields.Category == \"A\"";
        dataBand.Sorts =
        [
            new ReportSortDefinition { Expression = "Fields.Category", Direction = ReportSortDirection.Ascending },
            new ReportSortDefinition { Expression = "Fields.Amount", Direction = ReportSortDirection.Descending },
        ];
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<string> names = layout.Pages.SelectMany(page => page.Bands)
            .Where(band => band.Kind == ReportBandKind.Data)
            .Select(band => band.Components.Select(component => component.Content).OfType<TextLayoutContent>().First().Text)
            .ToList();

        Assert.Equal(["A30", "A10", "B40"], names);
    }
    /// <summary>
    /// 验证条件格式按数据行覆盖颜色和字体，并让 HTML 渲染跳过条件隐藏组件。
    /// </summary>
    [Fact]
    public async Task ComponentsCanApplyConditionalFormattingAndVisibility()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Name\":\"亏损\",\"Amount\":-5},{\"Name\":\"盈利\",\"Amount\":10}]";
        TextObject nameText = Assert.IsType<TextObject>(report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data).Components[0]);
        nameText.ConditionalFormats =
        [
            new ReportConditionalFormat { Condition = "Fields.Amount < 0", Foreground = "#ff0000", Background = "#fff0f0", FontSize = 14, Bold = true },
            new ReportConditionalFormat { Condition = "Fields.Amount > 0", Visible = false },
        ];
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<LayoutComponent> components = layout.Pages.SelectMany(page => page.Bands)
            .Where(band => band.Kind == ReportBandKind.Data)
            .Select(band => band.Components.Single(component => component.SourceName == nameText.Name)).ToList();
        RenderResult htmlResult = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = System.Text.Encoding.UTF8.GetString(htmlResult.Content);

        Assert.Equal("#ff0000", components[0].Foreground);
        Assert.Equal("#fff0f0", components[0].Background);
        Assert.Equal(14, components[0].FontSize);
        Assert.True(components[0].Bold);
        Assert.False(components[1].IsVisible);
        Assert.Contains("color:#ff0000", html);
        Assert.Contains("亏损", html);
        Assert.DoesNotContain("盈利", html);
    }
    /// <summary>
    /// 验证组件静态隐藏状态优先进入统一布局，并被 HTML 输出跳过。
    /// </summary>
    [Fact]
    public async Task StaticComponentVisibilityIsAppliedToLayoutAndRendering()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources[0].Source = "[{\"Name\":\"不应输出的客户\",\"Amount\":10}]";
        TextObject nameText = Assert.IsType<TextObject>(report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data).Components[0]);
        nameText.IsVisible = false;
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        LayoutComponent component = layout.Pages.SelectMany(page => page.Bands)
            .Where(band => band.Kind == ReportBandKind.Data)
            .Select(band => band.Components.Single(item => item.SourceName == nameText.Name)).Single();
        RenderResult htmlResult = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = System.Text.Encoding.UTF8.GetString(htmlResult.Content);

        Assert.False(component.IsVisible);
        Assert.DoesNotContain("不应输出的客户", html);
    }
    /// <summary>
    /// 验证从 DataBand 会按主从键在每条主记录之后展开，并保留从带自身的数据行表达式上下文。
    /// </summary>
    [Fact]
    public async Task DetailDataBandExpandsRowsUnderEachMasterRow()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources.Clear();
        report.DataSources.Add(new ReportDataSource { Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[{\"Id\":1,\"Name\":\"订单一\"},{\"Id\":2,\"Name\":\"订单二\"}]" });
        report.DataSources.Add(new ReportDataSource { Name = "Details", Kind = ReportDataSourceKind.Json, Source = "[{\"OrderId\":1,\"Product\":\"铅笔\"},{\"OrderId\":2,\"Product\":\"本子\"},{\"OrderId\":1,\"Product\":\"钢笔\"}]" });
        ReportPage page = report.Pages[0];
        ReportBand masterBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        masterBand.Name = "MasterData";
        masterBand.DataSourceName = "Orders";
        masterBand.Components = [new TextObject { Name = "OrderName", Expression = "[Fields.Name]", Width = 40, Height = 6 }];
        page.Bands.Insert(page.Bands.IndexOf(masterBand) + 1, new ReportBand
        {
            Name = "DetailData",
            Kind = ReportBandKind.Data,
            DataSourceName = "Details",
            ParentBandName = "MasterData",
            ParentKeyExpression = "Id",
            DetailKeyExpression = "OrderId",
            Height = 10,
            Sorts = [new ReportSortDefinition { Expression = "Product", Direction = ReportSortDirection.Ascending }],
            Components = [new TextObject { Name = "Product", Expression = "[Fields.Product]", Width = 40, Height = 6 }],
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<LayoutBand> dataBands = layout.Pages.SelectMany(item => item.Bands).Where(band => band.Kind == ReportBandKind.Data).ToList();
        List<string> values = dataBands.Select(band => Assert.IsType<TextLayoutContent>(band.Components[0].Content).Text).ToList();

        Assert.Equal(["MasterData", "DetailData", "DetailData", "MasterData", "DetailData"], dataBands.Select(band => band.SourceName));
        Assert.Equal(["订单一", "钢笔", "铅笔", "订单二", "本子"], values);
    }
    /// <summary>验证嵌套 DataBand 在未配置显式键时自动消费 Dictionary 复合键关系。</summary>
    [Fact]
    public async Task DetailDataBandUsesDictionaryCompositeRelation()
    {
        ReportDocument report = ReportTestFactory.CreateInvoiceReport();
        report.DataSources.Clear();
        report.DataSources.Add(new ReportDataSource { Name = "Orders", Kind = ReportDataSourceKind.Json, Source = "[{\"CompanyId\":\"A\",\"Id\":1,\"Name\":\"A-1\"},{\"CompanyId\":\"B\",\"Id\":1,\"Name\":\"B-1\"}]" });
        report.DataSources.Add(new ReportDataSource { Name = "Details", Kind = ReportDataSourceKind.Json, Source = "[{\"OrderCompanyId\":\"B\",\"OrderId\":1,\"Product\":\"B商品\"},{\"OrderCompanyId\":\"A\",\"OrderId\":1,\"Product\":\"A商品1\"},{\"OrderCompanyId\":\"A\",\"OrderId\":1,\"Product\":\"A商品2\"}]" });
        report.DataRelations = [new ReportDataRelation { Name = "WrongRelation", ParentDataSourceName = "Orders", ChildDataSourceName = "Details", ParentColumns = "CompanyId, Id", ChildColumns = "OrderCompanyId, MissingId" }, new ReportDataRelation { Name = "Orders_Details", ParentDataSourceName = "Orders", ChildDataSourceName = "Details", ParentColumns = "CompanyId, Id", ChildColumns = "OrderCompanyId, OrderId" }];
        ReportPage page = report.Pages[0];
        ReportBand masterBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        masterBand.Name = "MasterData";
        masterBand.DataSourceName = "Orders";
        masterBand.Components = [new TextObject { Name = "OrderName", Expression = "[Fields.Name]", Width = 40, Height = 6 }];
        page.Bands.Insert(page.Bands.IndexOf(masterBand) + 1, new ReportBand
        {
            Name = "DetailData",
            Kind = ReportBandKind.Data,
            DataSourceName = "Details",
            ParentBandName = "MasterData",
            RelationName = "Orders_Details",
            Height = 8,
            Components = [new TextObject { Name = "Product", Expression = "[Fields.Product]", Width = 40, Height = 6 }],
        });
        ReportExecutionContext context = await new ReportDataService().ResolveAsync(report);

        ReportLayoutDocument layout = await LayoutReportAsync(report, context);
        List<LayoutBand> dataBands = layout.Pages.SelectMany(item => item.Bands).Where(band => band.Kind == ReportBandKind.Data).ToList();
        List<string> values = dataBands.Select(band => Assert.IsType<TextLayoutContent>(band.Components[0].Content).Text).ToList();

        Assert.Equal(["MasterData", "DetailData", "DetailData", "MasterData", "DetailData"], dataBands.Select(band => band.SourceName));
        Assert.Equal(["A-1", "A商品1", "A商品2", "B-1", "B商品"], values);
    }
    private static async Task<ReportLayoutDocument> LayoutReportAsync(ReportDocument report, ReportExecutionContext executionContext)
    {
        BasicReportExpressionEvaluator evaluator = new();

        return await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = executionContext,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new ExpressionEvaluationOptions { ExecutionContext = context }),
        });
    }

    private static DataTable CreateSqlRows()
    {
        DataTable table = new();
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Quantity", typeof(int));
        table.Rows.Add("SQL商品", 7);
        return table;
    }

    private sealed class InMemoryDbConnection : DbConnection
    {
        /// <summary>设置时模拟读取期间触发取消但驱动忽略令牌；默认仍使用基类取消行为。</summary>
        public Action? BeforeRead { get; set; }
        /// <summary>记录真实释放入口是否调用，避免仅检查测试连接的逻辑状态。</summary>
        public bool WasDisposed { get; private set; }
        public Action<DbCommand>? ReaderClosed { get; set; }
        public InMemoryDbCommand? LastCommand { get; private set; }
        private readonly DataTable _table;
        private ConnectionState _state = ConnectionState.Closed;

        public InMemoryDbConnection(DataTable table)
        {
            _table = table;
        }

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => "InMemory";

        public override string DataSource => "InMemory";

        public override string ServerVersion => "1.0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close()
        {
            _state = ConnectionState.Closed;
        }

        /// <summary>模拟具体Provider在释放时关闭连接；DbConnection基类本身不维护测试状态。</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing) { WasDisposed = true; Close(); }
            base.Dispose(disposing);
        }

        public override void Open()
        {
            _state = ConnectionState.Open;
        }

        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Open();
            return Task.CompletedTask;
        }

        protected override DbCommand CreateDbCommand()
        {
            return LastCommand = new InMemoryDbCommand(this, _table);
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            throw new NotSupportedException("测试 SQL 连接不支持事务。");
        }
    }

    private sealed class InMemoryDbCommand : DbCommand
    {
        private readonly TestParameterCollection _parameters = new();
        public bool Executed { get; private set; }
        private readonly InMemoryDbConnection _connection;
        private readonly DataTable _table;

        public InMemoryDbCommand(InMemoryDbConnection connection, DataTable table)
        {
            _connection = connection;
            _table = table;
        }

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; } = 30;

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection
        {
            get => _connection;
            set { }
        }

        protected override DbParameterCollection DbParameterCollection => _parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery()
        {
            return _table.Rows.Count;
        }

        public override object? ExecuteScalar()
        {
            return _table.Rows.Count == 0 ? null : _table.Rows[0][0];
        }

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter()
        {
            return new TestParameter();
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            Executed = true;
            return new CloseCallbackReader(_table.CreateDataReader(), () => _connection.ReaderClosed?.Invoke(this), _connection.BeforeRead);
        }
    }

    /// <summary>模拟只有读取器关闭才填充输出值的数据库驱动。</summary>
    private sealed class CloseCallbackReader(DbDataReader inner, Action closed, Action? beforeRead = null) : DbDataReader
    {
        private bool _closed;
        public override void Close() { if (_closed) return; inner.Close(); _closed = true; closed(); }
        protected override void Dispose(bool disposing) { if (disposing) { Close(); inner.Dispose(); } base.Dispose(disposing); }
        public override int Depth => inner.Depth;
        public override int FieldCount => inner.FieldCount;
        public override bool HasRows => inner.HasRows;
        public override bool IsClosed => _closed;
        public override int RecordsAffected => inner.RecordsAffected;
        public override object this[int ordinal] => inner[ordinal];
        public override object this[string name] => inner[name];
        public override bool Read() => inner.Read();
        /// <summary>默认沿用基类取消行为；配置回调时刻意忽略令牌，模拟非协作驱动。</summary>
        public override Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            if (beforeRead is null) return base.ReadAsync(cancellationToken);
            beforeRead();
            return Task.FromResult(inner.Read());
        }
        public override bool NextResult() => inner.NextResult();
        public override string GetName(int ordinal) => inner.GetName(ordinal);
        public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);
        public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);
        public override object GetValue(int ordinal) => inner.GetValue(ordinal);
        public override int GetValues(object[] values) => inner.GetValues(values);
        public override int GetOrdinal(string name) => inner.GetOrdinal(name);
        public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);
        public override byte GetByte(int ordinal) => inner.GetByte(ordinal);
        public override long GetBytes(int ordinal, long offset, byte[]? buffer, int start, int length) => inner.GetBytes(ordinal, offset, buffer, start, length);
        public override char GetChar(int ordinal) => inner.GetChar(ordinal);
        public override long GetChars(int ordinal, long offset, char[]? buffer, int start, int length) => inner.GetChars(ordinal, offset, buffer, start, length);
        public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);
        public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);
        public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);
        public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);
        public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);
        public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);
        public override string GetString(int ordinal) => inner.GetString(ordinal);
        public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);
        public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);
        public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);
        public override System.Collections.IEnumerator GetEnumerator() => ((System.Collections.IEnumerable)inner).GetEnumerator();
    }

    private sealed class TestParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        [AllowNull] public override string ParameterName { get; set; } = string.Empty;
        [AllowNull] public override string SourceColumn { get; set; } = string.Empty;
        public override object? Value { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override int Size { get; set; }
        public override byte Precision { get; set; } = 7;
        public override byte Scale { get; set; } = 2;
        public override void ResetDbType() => DbType = DbType.String;
    }

    private sealed class TestParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];
        public override int Count => _items.Count;
        public override object SyncRoot => this;
        public override int Add(object value) { _items.Add((DbParameter)value); return _items.Count - 1; }
        public override void AddRange(Array values) { foreach (object value in values) Add(value); }
        public override void Clear() => _items.Clear();
        public override bool Contains(object value) => _items.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)_items).CopyTo(array, index);
        public override System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
        public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
        public override int IndexOf(string name) => _items.FindIndex(item => item.ParameterName == name);
        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _items.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _items.RemoveAt(index);
        public override void RemoveAt(string name) => RemoveAt(IndexOf(name));
        protected override DbParameter GetParameter(int index) => _items[index];
        protected override DbParameter GetParameter(string name) => _items[IndexOf(name)];
        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
        protected override void SetParameter(string name, DbParameter value) => SetParameter(IndexOf(name), value);
    }
}
