using System.Text.Json;
using ArtsReport.Data.Database;

namespace ArtsReport.Tests.Data;

/// <summary>核对无反射的数据库代理协议与原有设计器请求、预览数据和错误响应兼容。</summary>
public sealed class DatabaseProxyJsonTests
{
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

    /// <summary>空注册表不会触发外部连接，测试失败和非法动作仍返回小驼峰字段、未转义中文与明确的空载荷。</summary>
    [Fact]
    public async Task DispatcherRetainsFailureEnvelopeAndReadableChinese()
    {
        var dispatcher = new DatabaseActionDispatcher(new DatabaseMetadataService(new DatabaseProviderRegistry()));
        string failed = await dispatcher.DispatchJsonAsync("test", """{"PROVIDER":"sqlite"}""");
        using var document = JsonDocument.Parse(failed);
        Assert.False(document.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("sqlite", document.RootElement.GetProperty("data").GetProperty("provider").GetString());
        Assert.Contains("未注册", failed);

        string unknown = await dispatcher.DispatchJsonAsync("unknown", "{}");
        Assert.Equal("""{"success":false,"data":null,"error":"不支持的数据库代理动作：unknown。"}""", unknown);
    }
}
