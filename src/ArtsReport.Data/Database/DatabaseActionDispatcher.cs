using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using ArtsReport.Core;

namespace ArtsReport.Data.Database;

/// <summary>
/// 表示设计器通过 Web 服务端或桌面 WebView 桥发起的数据库代理操作请求。
/// </summary>
public sealed class DatabaseProxyRequest
{
    /// <summary>获取或设置提供程序名称。</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>获取或设置连接字符串。</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>获取或设置可选架构名。</summary>
    public string? Schema { get; set; }

    /// <summary>获取或设置可选表或视图名。</summary>
    public string? TableName { get; set; }

    /// <summary>获取或设置可选 SQL 语句或存储过程名。</summary>
    public string? Query { get; set; }

    /// <summary>获取或设置是否为存储过程。</summary>
    public bool IsStoredProcedure { get; set; }

    /// <summary>获取或设置可选查询参数定义。</summary>
    public List<ReportDataParameter> Parameters { get; set; } = [];

    /// <summary>获取或设置可选运行时参数值。</summary>
    public Dictionary<string, object?>? ParameterValues { get; set; }

    /// <summary>获取或设置最多返回行数（默认 50）。</summary>
    public int MaxRows { get; set; } = 50;

    /// <summary>获取或设置命令超时秒数。</summary>
    public int? CommandTimeout { get; set; }
}

/// <summary>
/// 表示数据库代理操作的统一响应包装。
/// </summary>
/// <typeparam name="T">成功时携带的数据载荷类型。</typeparam>
public sealed record DatabaseProxyResponse<T>(bool Success, T? Data, string? Error);

/// <summary>
/// 统一分发设计器的数据库代理动作（providers / test / tables / columns / preview），供 Web Server API 与桌面宿主消息桥共用唯一核心逻辑。
/// </summary>
public sealed class DatabaseActionDispatcher
{
    private static readonly DatabaseProxyJsonContext JsonContext = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    });

    private readonly DatabaseMetadataService _metadata;

    /// <summary>初始化 <see cref="DatabaseActionDispatcher"/> 实例。</summary>
    /// <param name="metadata">底层数据库元数据服务。</param>
    public DatabaseActionDispatcher(DatabaseMetadataService metadata)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    /// <summary>按动作名称和 JSON 载荷执行对应数据库操作，并返回统一 JSON 响应。</summary>
    /// <param name="action">动作名称：<c>providers</c>、<c>test</c>、<c>tables</c>、<c>columns</c> 或 <c>preview</c>。</param>
    /// <param name="payloadJson">序列化后的 <see cref="DatabaseProxyRequest"/> JSON 字符串。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含执行结果或中文错误信息的 JSON 响应正文。</returns>
    public async Task<string> DispatchJsonAsync(string action, string payloadJson, CancellationToken cancellationToken = default)
    {
        DatabaseProxyRequest request;
        try
        {
            request = JsonSerializer.Deserialize(payloadJson, JsonContext.DatabaseProxyRequest)
                ?? throw new ReportDataSourceException("数据库请求载荷不能为空。");
        }
        catch (JsonException error)
        {
            return SerializeError($"数据库请求格式不正确：{error.Message}");
        }

        return await DispatchAsync(action, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按动作名称和强类型请求对象执行对应数据库操作，并返回统一 JSON 响应。</summary>
    /// <param name="action">动作名称：<c>providers</c>、<c>test</c>、<c>tables</c>、<c>columns</c> 或 <c>preview</c>。</param>
    /// <param name="request">强类型请求对象。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>序列化后的 JSON 响应。</returns>
    public async Task<string> DispatchAsync(string action, DatabaseProxyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "providers":
                {
                    IReadOnlyList<DatabaseProviderInfo> providers = _metadata.ListProviders();
                    return JsonSerializer.Serialize(new DatabaseProxyResponse<IReadOnlyList<DatabaseProviderInfo>>(
                        true, providers, null), JsonContext.ProvidersResponse);
                }
                case "test":
                {
                    DatabaseConnectionTestResult result = await _metadata.TestConnectionAsync(
                        request.Provider,
                        request.ConnectionString,
                        request.CommandTimeout,
                        cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new DatabaseProxyResponse<DatabaseConnectionTestResult>(
                        result.Success, result, result.Success ? null : result.Message), JsonContext.ConnectionTestResponse);
                }
                case "tables":
                {
                    IReadOnlyList<DatabaseTableInfo> tables = await _metadata.ListTablesAsync(
                        request.Provider,
                        request.ConnectionString,
                        request.CommandTimeout,
                        cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new DatabaseProxyResponse<IReadOnlyList<DatabaseTableInfo>>(
                        true, tables, null), JsonContext.TablesResponse);
                }
                case "columns":
                {
                    IReadOnlyList<DatabaseColumnInfo> columns = await _metadata.ListColumnsAsync(
                        request.Provider,
                        request.ConnectionString,
                        request.Schema,
                        request.TableName ?? string.Empty,
                        request.CommandTimeout,
                        cancellationToken).ConfigureAwait(false);
                    string defaultSql = _metadata.BuildDefaultSelectSql(request.Provider, request.Schema, request.TableName ?? string.Empty);
                    return JsonSerializer.Serialize(new DatabaseProxyResponse<DatabaseColumnsResponse>(
                        true, new DatabaseColumnsResponse(columns, defaultSql), null), JsonContext.ColumnsResponse);
                }
                case "preview":
                {
                    DatabaseQueryPreviewResult preview = await _metadata.PreviewQueryAsync(new DatabaseQueryPreviewRequest
                    {
                        Provider = request.Provider,
                        ConnectionString = request.ConnectionString,
                        Query = request.Query,
                        Schema = request.Schema,
                        TableName = request.TableName,
                        IsStoredProcedure = request.IsStoredProcedure,
                        Parameters = request.Parameters,
                        ParameterValues = request.ParameterValues,
                        MaxRows = request.MaxRows,
                        CommandTimeout = request.CommandTimeout,
                    }, cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new DatabaseProxyResponse<DatabaseQueryPreviewResult>(
                        true, preview, null), JsonContext.PreviewResponse);
                }
                default:
                    return SerializeError($"不支持的数据库代理动作：{action}。");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            return SerializeError(error.Message);
        }
    }

    /// <summary>统一返回无载荷的失败响应，保留已有的中文错误和空数据字段。</summary>
    /// <param name="message">向设计器展示的错误说明。</param>
    /// <returns>符合代理协议的 JSON 正文。</returns>
    private static string SerializeError(string message) =>
        JsonSerializer.Serialize(new DatabaseProxyResponse<object>(false, null, message), JsonContext.ErrorResponse);
}

/// <summary>表示单表列架构查询的响应载荷，同时返回适配目标数据库方言的默认 SELECT 语句。</summary>
/// <param name="Columns">列架构集合。</param>
/// <param name="DefaultSelectSql">适配方言的默认全表 SELECT 语句。</param>
public sealed record DatabaseColumnsResponse(
    IReadOnlyList<DatabaseColumnInfo> Columns,
    string DefaultSelectSql);
