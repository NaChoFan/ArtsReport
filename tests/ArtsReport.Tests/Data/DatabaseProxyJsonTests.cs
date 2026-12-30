using System.Text.Json;
using Microsoft.Data.Sqlite;
using ArtsReport.Core;
using ArtsReport.Data.Database;
using ArtsReport.Data.Providers;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Data;

/// <summary>核对无反射的数据库代理协议与原有设计器请求、预览数据和错误响应兼容。</summary>
public sealed class DatabaseProxyJsonTests
{
    /// <summary>试运行只传本条 SQL 引用的授权参数。调整映射、查询或数据库后，不能复用宿主提供的临时值。</summary>
    /// <returns>核对 SQLite 返回值和发送给代理的参数，不连接外部服务。</returns>
    [Fact]
    public async Task SqlPreviewUsesOnlyTheOriginalQueryInputs()
    {
        var state = CreateOrderDesigner();
        var source = Assert.Single(state.Report.DataSources);
        var connection = Assert.Single(state.Report.DataConnections);
        var dispatch = state.DatabaseProxyInvoker!;
        string payload = string.Empty;
        state.DatabaseProxyInvoker = (action, body, token) => dispatch(action, payload = body, token);
        Assert.True(await state.ApplyPreviewDataAsync(OrderSample), state.ErrorMessage);
        Assert.Equal(1002, await ReadOrderIdAsync(state, source));
        Assert.DoesNotContain("Private", payload);
        Assert.DoesNotContain("9047", payload);
        Assert.Equal("1001", state.Report.FindParameter("OrderId")!.DefaultValue);

        var parameter = Assert.Single(source.Parameters);
        parameter.Expression = "[Parameters.Private]";
        Assert.Equal(7, await ReadOrderIdAsync(state, source));
        Assert.DoesNotContain("9047", payload);
        parameter.Expression = "[Parameters.OrderId]";
        source.Query += " LIMIT 1";
        Assert.Equal(1001, await ReadOrderIdAsync(state, source));
        source.Query = "SELECT @OrderId AS OrderId";
        connection.ConnectionString = "Data Source=:memory:;Pooling=True";
        Assert.Equal(1001, await ReadOrderIdAsync(state, source));
    }

    /// <summary>撤下临时预览或切到结构相同的另一份模板后，原参数不会继续影响 SQL 试运行。</summary>
    /// <returns>完成切换前后真实 SQLite 取值核对的任务。</returns>
    [Fact]
    public async Task RevocationAndTemplateSwitchRemoveSqlPreviewValues()
    {
        var state = CreateOrderDesigner();
        var source = Assert.Single(state.Report.DataSources);
        string template = await state.CaptureSavePointAsync();
        Assert.True(await state.ApplyPreviewDataAsync(OrderSample), state.ErrorMessage);
        Assert.Equal(1002, await ReadOrderIdAsync(state, source));
        Assert.Equal(template, await state.CaptureSavePointAsync());
        state.RevokePreviewData();
        Assert.Equal(1001, await ReadOrderIdAsync(state, source));
        Assert.True(await state.ApplyPreviewDataAsync(OrderSample), state.ErrorMessage);
        await state.OpenTemplateAsync(template, "another.artsreport.json");
        Assert.Null(state.ErrorMessage);
        Assert.Equal(1001, await ReadOrderIdAsync(state, Assert.Single(state.Report.DataSources)));
    }

    private const string OrderSample = """
        {"version":1,"dataSources":{"Items":[]},"parameters":{"OrderId":1002,"Private":9047}}
        """;

    /// <summary>准备一条有意只引用订单号的示例查询，并为无关参数提供不同的默认值。</summary>
    /// <returns>使用独立 SQLite 内存连接、尚未加载临时预览数据的设计器。</returns>
    internal static DesignerState CreateOrderDesigner()
    {
        var registry = new DatabaseProviderRegistry().Register(new SqliteProviderFactory(cs => new SqliteConnection(cs)));
        var dispatcher = new DatabaseActionDispatcher(new DatabaseMetadataService(registry));
        DesignerState state = new() { DatabaseProxyInvoker = dispatcher.DispatchJsonAsync };
        state.NewBlankReport();
        state.Report.DataConnections.Add(new ReportDataConnection
        {
            Name = "Sales", Provider = "SQLiteDataConnection", ConnectionString = "Data Source=:memory:;Pooling=False",
        });
        state.Report.Parameters.Add(new ReportParameter { Name = "OrderId", DataType = "Int32", DefaultValue = "1001" });
        state.Report.Parameters.Add(new ReportParameter { Name = "Private", DataType = "Int32", DefaultValue = "7" });
        state.Report.DataSources.Add(new ReportDataSource
        {
            Name = "Items", Kind = ReportDataSourceKind.Sql, ConnectionName = "Sales",
            Query = "SELECT @OrderId AS OrderId",
            Parameters = [new ReportDataParameter { Name = "@OrderId", DataType = "Int32", Expression = "[Parameters.OrderId]" }],
        });
        return state;
    }

    /// <summary>通过与设置窗口相同的代理调用验证参数已实际绑定到 SQLite 查询。</summary>
    /// <param name="state">当前设计器会话。</param>
    /// <param name="source">模板中的订单查询。</param>
    /// <returns>唯一一行返回的订单号。</returns>
    private static async Task<int> ReadOrderIdAsync(DesignerState state, ReportDataSource source)
    {
        var result = await state.PreviewSqlDataSourceAsync(source);
        return Assert.IsType<JsonElement>(Assert.Single(result.Rows)["OrderId"]).GetInt32();
    }

    /// <summary>设计器向 SQLite 代理传递报表默认值，保持查询参数、中文列值与查询结果的 JSON 类型。</summary>
    /// <returns>完成参数绑定、查询试运行和 F5 临时数据加载的检查。</returns>
    [Fact]
    public async Task DesignerPreviewBindsReportParametersThroughProxy()
    {
        var registry = new DatabaseProviderRegistry().Register(new SqliteProviderFactory(cs => new SqliteConnection(cs)));
        var dispatcher = new DatabaseActionDispatcher(new DatabaseMetadataService(registry));
        DesignerState state = new() { DatabaseProxyInvoker = dispatcher.DispatchJsonAsync };
        state.Report.DataConnections.Add(new ReportDataConnection
        {
            Name = "Sales", Provider = "SQLiteDataConnection", ConnectionString = "Data Source=:memory:;Pooling=False",
        });
        state.Report.Parameters.Add(new ReportParameter { Name = "OrderId", DataType = "Int32", DefaultValue = "1002" });
        var source = new ReportDataSource
        {
            Name = "OrderItems", Kind = ReportDataSourceKind.Sql, ConnectionName = "Sales",
            Query = "SELECT @OrderId AS OrderId, '便签纸' AS Name, NULL AS Note",
            Parameters = [new ReportDataParameter { Name = "@OrderId", DataType = "Int32", Expression = "[Parameters.OrderId]" }],
        };
        state.Report.DataSources.Add(source);

        var preview = await state.PreviewSqlDataSourceAsync(source);
        var row = Assert.Single(preview.Rows);
        Assert.Equal(1002, Assert.IsType<JsonElement>(row["OrderId"]).GetInt32());
        Assert.Equal("便签纸", Assert.IsType<JsonElement>(row["Name"]).GetString());
        Assert.Null(row["Note"]);
        Assert.True(await state.ApplyDatabasePreviewDataAsync(source, preview), state.StatusMessage);
    }

    /// <summary>代理按参数声明转换数字、布尔和空值，大额小数与长整数不能先转换成双精度浮点数。</summary>
    /// <returns>校验 SQLite 实际收到的参数值及返回的列类型。</returns>
    [Fact]
    public async Task DispatchJsonBindsExactNumericAndNullableValues()
    {
        var registry = new DatabaseProviderRegistry().Register(new SqliteProviderFactory(cs => new SqliteConnection(cs)));
        var dispatcher = new DatabaseActionDispatcher(new DatabaseMetadataService(registry));
        const string request = """
            {
              "provider":"SQLiteDataConnection", "connectionString":"Data Source=:memory:;Pooling=False",
              "query":"SELECT @id AS Id, @amount AS Amount, @flag AS Flag, @note AS Note",
              "parameters":[
                {"name":"@id","dataType":"Int64","expression":"[Parameters.Id]"},
                {"name":"@amount","dataType":"Decimal","expression":"[Parameters.Amount]"},
                {"name":"@flag","dataType":"Boolean","expression":"[Parameters.Flag]"},
                {"name":"@note","dataType":"String","expression":"[Parameters.Note]"}
              ],
              "parameterValues":{"Id":9223372036854775807,"Amount":123456789012345678.12345678,"Flag":true,"Note":null}
            }
            """;
        using var json = JsonDocument.Parse(await dispatcher.DispatchJsonAsync("preview", request));
        var result = json.RootElement;
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetProperty("error").GetString());
        var row = result.GetProperty("data").GetProperty("rows")[0];
        Assert.Equal(long.MaxValue, row.GetProperty("Id").GetInt64());
        Assert.Equal("123456789012345678.12345678", row.GetProperty("Amount").GetString());
        Assert.Equal(1, row.GetProperty("Flag").GetInt32());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("Note").ValueKind);
    }

    /// <summary>兼容大小写混用和带引号的数字，保留参数名大小写与未知参数值的 JSON 类型。</summary>
    [Fact]
    public void RequestPreservesWebDefaultsAndParameterValues()
    {
        const string json = """
            {"PROVIDER":"sqlite","maxRows":"12","parameters":[{"name":"@Fee","precision":"18"}],
             "parameterValues":{"MinFee":123456789012345678.12345678,"Other":null}}
            """;
        var request = JsonSerializer.Deserialize(json, DatabaseProxyJsonContext.Default.DatabaseProxyRequest);

        Assert.NotNull(request);
        Assert.Equal("sqlite", request.Provider);
        Assert.Equal(12, request.MaxRows);
        Assert.Equal((byte)18, Assert.Single(request.Parameters).Precision);
        Assert.NotNull(request.ParameterValues);
        Assert.Equal(123456789012345678.12345678m, Assert.IsType<JsonElement>(request.ParameterValues["MinFee"]).GetDecimal());
        Assert.Null(request.ParameterValues["Other"]);
    }

    /// <summary>样本列名保持原样，所有预览标量按原 JSON 类型写出，精确金额与无符号大整数不经浮点转换。</summary>
    [Fact]
    public void PreviewSupportsAllBoxedDatabaseScalars()
    {
        Dictionary<string, object?> row = new()
        {
            ["Name"] = "示例", ["Done"] = true, ["Empty"] = null,
            ["A"] = (byte)1, ["B"] = (sbyte)-2, ["C"] = (short)-3, ["D"] = (ushort)4,
            ["E"] = -5, ["F"] = 6U, ["G"] = -7L, ["H"] = ulong.MaxValue,
            ["I"] = 0.25F, ["J"] = 0.125, ["Fee"] = 123456789012345678.12345678m,
        };
        DatabaseQueryPreviewResult preview = new([], [row], false, 12);
        DatabaseProxyResponse<DatabaseQueryPreviewResult> response = new(true, preview, null);
        string json = JsonSerializer.Serialize(response, DatabaseProxyJsonContext.Default.PreviewResponse);
        using var document = JsonDocument.Parse(json);
        JsonElement actual = document.RootElement.GetProperty("data").GetProperty("rows")[0];

        Assert.Equal("示例", actual.GetProperty("Name").GetString());
        Assert.True(actual.GetProperty("Done").GetBoolean());
        Assert.Equal(JsonValueKind.Null, actual.GetProperty("Empty").ValueKind);
        Assert.Equal(ulong.MaxValue, actual.GetProperty("H").GetUInt64());
        Assert.Equal(123456789012345678.12345678m, actual.GetProperty("Fee").GetDecimal());
        Assert.Equal(11, actual.EnumerateObject().Count(field => field.Value.ValueKind == JsonValueKind.Number));
    }

    /// <summary>空注册表不会触发外部连接，驱动列表、测试失败和非法动作均返回小驼峰字段、未转义中文与预期载荷。</summary>
    [Fact]
    public async Task DispatcherRetainsFailureEnvelopeAndReadableChinese()
    {
        var dispatcher = new DatabaseActionDispatcher(new DatabaseMetadataService(new DatabaseProviderRegistry()));
        string emptyProviders = await dispatcher.DispatchJsonAsync("providers", "{}");
        using var emptyProvidersDoc = JsonDocument.Parse(emptyProviders);
        Assert.True(emptyProvidersDoc.RootElement.GetProperty("success").GetBoolean());
        Assert.Empty(emptyProvidersDoc.RootElement.GetProperty("data").EnumerateArray());

        string failed = await dispatcher.DispatchJsonAsync("test", """{"PROVIDER":"sqlite"}""");
        using var document = JsonDocument.Parse(failed);
        Assert.False(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("sqlite", document.RootElement.GetProperty("data").GetProperty("provider").GetString());
        Assert.Contains("未注册", failed);

        string unknown = await dispatcher.DispatchJsonAsync("unknown", "{}");
        Assert.Equal("""{"success":false,"data":null,"error":"不支持的数据库代理动作：unknown。"}""", unknown);
    }

    /// <summary>驱动清单响应按小驼峰与可空枚举完整往返序列化。</summary>
    [Fact]
    public void ProvidersResponseRoundTripsWithSourceGeneration()
    {
        IReadOnlyList<DatabaseProviderInfo> items =
        [
            new("SQLiteDataConnection", "SQLite", DatabaseProviderKind.Sqlite, null, "Data Source=report.db;"),
            new("GreenplumDataConnection", "Greenplum", DatabaseProviderKind.PostgreSql, 5432, "Host=127.0.0.1;"),
        ];
        string json = JsonSerializer.Serialize(new DatabaseProxyResponse<IReadOnlyList<DatabaseProviderInfo>>(true, items, null), DatabaseProxyJsonContext.Default.ProvidersResponse);
        var restored = JsonSerializer.Deserialize(json, DatabaseProxyJsonContext.Default.ProvidersResponse);

        Assert.NotNull(restored);
        Assert.True(restored.Success);
        Assert.Equal(2, restored.Data!.Count);
        Assert.Equal("SQLiteDataConnection", restored.Data[0].ProviderName);
        Assert.Equal(DatabaseProviderKind.Sqlite, restored.Data[0].Kind);
        Assert.Equal("Greenplum", restored.Data[1].DisplayName);
        Assert.Equal(5432, restored.Data[1].DefaultPort);
    }
}
