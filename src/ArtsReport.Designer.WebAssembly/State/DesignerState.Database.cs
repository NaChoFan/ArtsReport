using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;
using ArtsReport.Core;
using ArtsReport.Data.Database;
using ArtsReport.Designer.WebAssembly.State.Queries;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 提供设计器中宿主数据库驱动发现、数据连接测试、库表架构浏览、批量导入 SQL 数据源以及 SQL 试运行预览数据灌入能力。
/// </summary>
public sealed partial class DesignerState
{
    // 发布裁剪可能移除记录类型的构造参数名。与宿主共用生成的协议元数据，避免运行时反射。
    private static readonly DatabaseProxyJsonContext DatabaseJson = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    });

    // 设置窗口只保留最后一次请求。已加载的 F5 样本独立持有查询身份，不保留代理返回的表对象。
    private SqlPreviewTrial? _sqlTrial;
    private DatabaseQueryPreviewResult? _sqlResult;
    private SqlPreviewTrial? _appliedSqlTrial;
    private const string ExpiredSqlTrial = "数据源、查询或预览授权已变化，请重新试运行 SQL。";

    /// <summary>已加载到 F5 的 SQL 样本来源与行数提示。非 SQL 预览或撤回授权时为空。</summary>
    internal string? SqlPreviewSummary { get; private set; }

    /// <summary>在每次模板内容编辑后撤下已经失效的结果，避免改回原文本时复用旧样本。</summary>
    private void CheckSqlTrialsAfterEdit()
    {
        if (_sqlTrial is { } trial && !IsCurrentSqlTrial(trial)) _sqlResult = null;
        if (_appliedSqlTrial is { } applied && !IsCurrentSqlTrial(applied)) SqlPreviewSummary = null;
    }

    /// <summary>判断当前选中源是否需要因查询定义改变而提醒用户重新试运行。</summary>
    /// <param name="source">设置窗口中当前选中的源。</param>
    /// <returns>上次试运行属于该源且已失效时返回真。</returns>
    internal bool IsSqlPreviewExpired(ReportDataSource source) =>
        (_sqlTrial ?? _appliedSqlTrial) is { Expired: true } expired && ReferenceEquals(expired.Source, source);

    /// <summary>切换数据源或关闭设置时同时撤下待应用的结果和未完成请求，不取消已明确加载的 F5 数据。</summary>
    internal void DiscardSqlPreview()
    {
        _sqlTrial = null;
        _sqlResult = null;
    }

    /// <summary>仅显示选中源最近一次有效的结果；同名对象、过期查询和未完成请求均不可用。</summary>
    /// <param name="source">界面实际选中的源。</param>
    /// <returns>可显示的试运行样本，失效时为空。</returns>
    internal DatabaseQueryPreviewResult? GetSqlPreviewResult(ReportDataSource source) =>
        _sqlTrial is { } trial && ReferenceEquals(source, trial.Source) && IsCurrentSqlTrial(trial) ? _sqlResult : null;

    /// <summary>将查询时的身份与当前报表实际绑定的连接、参数和查询逐项核对。</summary>
    /// <param name="trial">发出代理请求前捕获的定义。</param>
    /// <returns>源和输入未改变时返回真。</returns>
    private bool IsCurrentSqlTrial(SqlPreviewTrial trial) =>
        trial.Matches(Report, ResolveConnectionForDataSource(trial.Source));

    /// <summary>获取集成系统当前注册并向设计器公开的数据库驱动清单。</summary>
    public IReadOnlyList<DatabaseProviderInfo> HostDatabaseProviders { get; private set; } = [];

    /// <summary>获取是否已完成至少一次宿主驱动探测。</summary>
    public bool HostDatabaseProvidersLoaded { get; private set; }

    /// <summary>获取当前设计器是否已连接到集成系统数据库代理通道。</summary>
    public bool HostDatabaseProxyAvailable { get; private set; }

    /// <summary>获取最近一次驱动探测的说明或空状态提示。</summary>
    public string? HostDatabaseProvidersMessage { get; private set; }

    /// <summary>从集成系统宿主（桌面 WebView 桥或同源 Server API）刷新可用数据库驱动清单。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>集成系统当前提供的数据库驱动列表。</returns>
    public async Task<IReadOnlyList<DatabaseProviderInfo>> RefreshHostDatabaseProvidersAsync(
        CancellationToken cancellationToken = default)
    {
        if (DatabaseProxyInvoker is null && _browserRuntime is null)
        {
            HostDatabaseProxyAvailable = false;
            HostDatabaseProviders = [];
            HostDatabaseProvidersMessage = "未连接到集成系统宿主，暂无法获取集成系统提供的数据库驱动。";
            HostDatabaseProvidersLoaded = true;
            NotifyChanged();
            return HostDatabaseProviders;
        }

        var response = await InvokeDatabaseProxyAsync(
            "providers", new DatabaseProxyRequest(), DatabaseJson.ProvidersResponse, cancellationToken);

        if (response.Success && response.Data is not null)
        {
            HostDatabaseProxyAvailable = true;
            HostDatabaseProviders = response.Data;
            HostDatabaseProvidersMessage = response.Data.Count == 0
                ? "当前集成系统未注册可用数据库驱动，报表数据请由集成系统直接注入或联系集成方注册驱动。"
                : null;
        }
        else
        {
            HostDatabaseProxyAvailable = false;
            HostDatabaseProviders = [];
            HostDatabaseProvidersMessage = string.IsNullOrWhiteSpace(response.Error)
                ? "未连接到集成系统宿主，暂无法获取集成系统提供的数据库驱动。"
                : response.Error;
        }

        HostDatabaseProvidersLoaded = true;
        NotifyChanged();
        return HostDatabaseProviders;
    }

    /// <summary>将受控 SQL 查询计划原子写入当前报表模板，单次操作支持撤销与重做。</summary>
    /// <param name="plan">经校验的多方言单表查询计划。</param>
    /// <returns>成功返回空字符串；失败返回可直接展示的中文说明且不修改模板。</returns>
    internal string AddSqlQuery(SqlQueryPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (IsBusy) return "报表正在处理中，请稍后重试。";
        if (Report.DataSources.Any(source => string.Equals(source.Name, plan.SourceName, StringComparison.OrdinalIgnoreCase)))
            return $"数据源名称“{plan.SourceName}”已存在，请使用新名称。";

        if (plan.ReuseExistingConnection)
        {
            bool exists = Report.DataConnections.Any(connection =>
                string.Equals(connection.Name, plan.ConnectionName, StringComparison.OrdinalIgnoreCase));
            if (!exists) return $"未找到要复用的数据连接“{plan.ConnectionName}”。";

            ReportDataSource reusedSource = plan.CreateDataSource();
            CaptureEditSnapshot();
            Report.DataSources.Add(reusedSource);
            StatusMessage = $"已生成数据源 {plan.SourceName}（复用连接 {plan.ConnectionName}）。";
            MarkChanged();
            return string.Empty;
        }

        if (Report.DataConnections.Any(connection => string.Equals(connection.Name, plan.ConnectionName, StringComparison.OrdinalIgnoreCase)))
            return $"连接名称“{plan.ConnectionName}”已存在，请改为复用已有连接或使用新名称。";

        ReportDataConnection createdConnection = plan.CreateConnection();
        ReportDataSource createdSource = plan.CreateDataSource();
        CaptureEditSnapshot();
        Report.DataConnections.Add(createdConnection);
        Report.DataSources.Add(createdSource);
        StatusMessage = $"已生成数据源 {plan.SourceName} 与逻辑连接 {plan.ConnectionName}。";
        MarkChanged();
        return string.Empty;
    }

    /// <summary>通过桌面宿主或 Server 代理测试指定数据连接能否正常打开。</summary>
    /// <param name="connection">要测试的数据连接定义。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>连接测试结果。</returns>
    public async Task<DatabaseConnectionTestResult> TestDatabaseConnectionAsync(
        ReportDataConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        DatabaseProxyRequest request = new()
        {
            Provider = connection.Provider,
            ConnectionString = connection.ConnectionString,
            CommandTimeout = connection.CommandTimeout,
        };
        var response = await InvokeDatabaseProxyAsync("test", request, DatabaseJson.ConnectionTestResponse, cancellationToken);
        if (response.Data is not null) return response.Data;
        return new DatabaseConnectionTestResult(false, connection.Provider, string.Empty, 0, response.Error ?? "连接测试失败。");
    }

    /// <summary>通过桌面宿主或 Server 代理列出指定数据连接的全部表与视图。</summary>
    /// <param name="connection">目标数据连接。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表与视图列表。</returns>
    public async Task<IReadOnlyList<DatabaseTableInfo>> ListDatabaseTablesAsync(
        ReportDataConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        DatabaseProxyRequest request = new()
        {
            Provider = connection.Provider,
            ConnectionString = connection.ConnectionString,
            CommandTimeout = connection.CommandTimeout,
        };
        var response = await InvokeDatabaseProxyAsync("tables", request, DatabaseJson.TablesResponse, cancellationToken);
        if (!response.Success || response.Data is null)
            throw new InvalidOperationException(response.Error ?? "拉取数据库表清单失败。");
        return response.Data;
    }

    /// <summary>通过桌面宿主或 Server 代理查询指定表的列架构与方言默认 SELECT 语句。</summary>
    /// <param name="connection">目标数据连接。</param>
    /// <param name="schema">可选架构名。</param>
    /// <param name="tableName">表或视图名。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>列架构与默认查询语句。</returns>
    public async Task<DatabaseColumnsResponse> ListDatabaseColumnsAsync(
        ReportDataConnection connection,
        string? schema,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        DatabaseProxyRequest request = new()
        {
            Provider = connection.Provider,
            ConnectionString = connection.ConnectionString,
            Schema = schema,
            TableName = tableName,
            CommandTimeout = connection.CommandTimeout,
        };
        var response = await InvokeDatabaseProxyAsync("columns", request, DatabaseJson.ColumnsResponse, cancellationToken);
        if (!response.Success || response.Data is null)
            throw new InvalidOperationException(response.Error ?? $"读取表“{tableName}”字段架构失败。");
        return response.Data;
    }

    /// <summary>通过桌面宿主或 Server 代理试运行指定 SQL 数据源并返回列架构与样本数据。</summary>
    /// <param name="source">目标 SQL 数据源。</param>
    /// <param name="maxRows">最多返回行数（默认 50）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>查询预览结果。</returns>
    public async Task<DatabaseQueryPreviewResult> PreviewSqlDataSourceAsync(
        ReportDataSource source,
        int maxRows = 50,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        DiscardSqlPreview();
        if (!Report.DataSources.Contains(source) || source.Kind != ReportDataSourceKind.Sql)
            throw new InvalidOperationException("请先选择当前报表中的 SQL 数据源。");
        ReportDataConnection connection = ResolveConnectionForDataSource(source)
            ?? throw new InvalidOperationException($"请先为数据源“{source.Name}”选择一个有效的数据连接。");

        var paramValues = SqlPreviewTrial.ReadDefaults(Report, source);
        var trial = new SqlPreviewTrial(Report, source, connection, paramValues);
        _sqlTrial = trial;

        // 仅向本次查询提供已明确引用的参数。换稿、撤销授权或修改目标后只使用模板默认值。
        if (_previewData is not null && ReferenceEquals(_previewDataOwner, Report) && Report.DataSources.Contains(source) &&
            _sqlPreviewScopes.TryGetValue(source, out var scope) && scope.Matches(connection))
            _previewData.ApplySqlParameterOverrides(paramValues, scope.Names);

        DatabaseProxyRequest request = new()
        {
            Provider = connection.Provider,
            ConnectionString = connection.ConnectionString,
            Query = source.Query,
            TableName = source.TableName,
            IsStoredProcedure = source.IsStoredProcedure,
            Parameters = source.Parameters.ToList(),
            ParameterValues = paramValues,
            MaxRows = maxRows,
            CommandTimeout = connection.CommandTimeout,
        };
        var response = await InvokeDatabaseProxyAsync("preview", request, DatabaseJson.PreviewResponse, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!ReferenceEquals(_sqlTrial, trial) || !IsCurrentSqlTrial(trial))
            throw new InvalidOperationException(ExpiredSqlTrial);
        if (!response.Success || response.Data is null)
            throw new InvalidOperationException(response.Error ?? "执行 SQL 预览失败。");
        _sqlResult = response.Data;
        return response.Data;
    }

    /// <summary>将勾选的数据库表与列架构批量导入为模板 SQL 数据源，单步支持撤销。</summary>
    /// <param name="connection">所属数据连接。</param>
    /// <param name="tables">已探测列架构的表集合。</param>
    /// <returns>本次新创建的数据源名称集合。</returns>
    public IReadOnlyList<string> ImportDatabaseTables(
        ReportDataConnection connection,
        IReadOnlyList<(DatabaseTableInfo Table, DatabaseColumnsResponse Schema)> tables)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tables);
        if (tables.Count == 0) return [];

        CaptureEditSnapshot();
        List<string> createdNames = [];
        HashSet<string> existingNames = Report.DataSources
            .Select(item => item.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach ((DatabaseTableInfo table, DatabaseColumnsResponse schema) in tables)
        {
            string uniqueName = MakeUniqueDataSourceName(table.Name, existingNames);
            existingNames.Add(uniqueName);
            ReportDataSource created = new()
            {
                Name = uniqueName,
                Alias = table.Name,
                Enabled = true,
                Kind = ReportDataSourceKind.Sql,
                ConnectionName = connection.Name,
                TableName = table.QualifiedName,
                Query = schema.DefaultSelectSql,
                Fields = schema.Columns.Select(col => new ReportDataField
                {
                    Name = col.Name,
                    DisplayName = col.Name,
                    DataType = col.ClrTypeName,
                    Enabled = true,
                }).ToList(),
            };
            Report.DataSources.Add(created);
            createdNames.Add(uniqueName);
        }

        StatusMessage = $"已从连接“{connection.Name}”导入 {createdNames.Count} 个数据表：{string.Join("、", createdNames)}。";
        MarkChanged();
        return createdNames;
    }

    /// <summary>将 SQL 试运行或表元数据探测得到的列架构同步到指定数据源，保留已有显示名与计算字段。</summary>
    /// <param name="source">目标数据源。</param>
    /// <param name="columns">最新列架构。</param>
    /// <returns>新增和更新的字段总数。</returns>
    public int SyncDataSourceFieldsFromColumns(ReportDataSource source, IReadOnlyList<DatabaseColumnInfo> columns)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0) return 0;

        CaptureEditSnapshot();
        int changed = 0;
        foreach (DatabaseColumnInfo column in columns)
        {
            ReportDataField? existing = source.Fields.FirstOrDefault(item =>
                string.Equals(item.Name, column.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                source.Fields.Add(new ReportDataField
                {
                    Name = column.Name,
                    DisplayName = column.Name,
                    DataType = column.ClrTypeName,
                    Enabled = true,
                });
                changed++;
            }
            else if (!string.Equals(existing.DataType, column.ClrTypeName, StringComparison.Ordinal))
            {
                existing.DataType = column.ClrTypeName;
                changed++;
            }
        }

        StatusMessage = changed > 0
            ? $"已同步数据源“{source.Name}”的 {columns.Count} 个字段架构（更新/新增 {changed} 项）。"
            : $"数据源“{source.Name}”的 {columns.Count} 个字段架构已是最新。";
        MarkChanged();
        return changed;
    }

    /// <summary>将数据库试运行查出的真实样本数据注入当前设计器 F5 预览会话（不写入模板文件）。</summary>
    /// <param name="source">当前预览的数据源。</param>
    /// <param name="preview">查询返回的样本数据。</param>
    /// <returns>注入是否成功。</returns>
    public async Task<bool> ApplyDatabasePreviewDataAsync(ReportDataSource source, DatabaseQueryPreviewResult preview)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(preview);
        if (_sqlTrial is not { } trial || !source.Enabled || !ReferenceEquals(GetSqlPreviewResult(source), preview))
        {
            SetError(ExpiredSqlTrial);
            return false;
        }

        JsonObject tablesNode = new();
        List<string> emptySources = [];
        foreach (ReportDataSource enabled in Report.DataSources.Where(item => item.Enabled))
        {
            if (ReferenceEquals(enabled, source))
            {
                JsonArray rowsArray = new();
                foreach (Dictionary<string, object?> row in preview.Rows)
                {
                    JsonObject rowObj = new();
                    // 代理返回的列值已是 JSON 标量，本地直接提供的 CLR 标量按协议类型写入。
                    foreach (var (name, value) in row)
                        rowObj[name] = value switch
                        {
                            null => null,
                            JsonElement scalar => JsonValue.Create(scalar),
                            _ => JsonSerializer.SerializeToNode(value, DatabaseJson.Object),
                        };
                    rowsArray.Add(rowObj);
                }
                tablesNode[enabled.Name] = rowsArray;
            }
            else
            {
                tablesNode[enabled.Name] = new JsonArray();
                emptySources.Add(enabled.Name);
            }
        }

        JsonObject envelope = new()
        {
            ["version"] = 1,
            ["dataSources"] = tablesNode,
            ["parameters"] = new JsonObject(),
        };
        string json = envelope.ToJsonString(DatabaseJson.Options);
        bool applied = await ApplyPreviewDataAsync(json, PreviewDataScope, trial);
        if (applied)
        {
            string otherTables = emptySources.Count == 0 ? string.Empty : $"「{string.Join("」、「", emptySources)}」按空表预览。";
            string limit = preview.Truncated ? "前 " : string.Empty;
            SqlPreviewSummary = $"SQL 样本「{source.Name}」{limit}{preview.Rows.Count} 行。{otherTables}";
            StatusMessage = $"已加载到 F5。{SqlPreviewSummary}";
            NotifyChanged();
        }
        return applied;
    }

    private ReportDataConnection? ResolveConnectionForDataSource(ReportDataSource source)
    {
        if (!string.IsNullOrWhiteSpace(source.ConnectionName))
        {
            return Report.DataConnections.FirstOrDefault(item =>
                string.Equals(item.Name, source.ConnectionName, StringComparison.OrdinalIgnoreCase));
        }
        return Report.DataConnections.Count == 1 ? Report.DataConnections[0] : null;
    }

    /// <summary>获取或设置可选的本地/测试数据库代理调用委托；为空时通过浏览器或桌面宿主桥调用。</summary>
    public Func<string, string, CancellationToken, Task<string>>? DatabaseProxyInvoker { get; set; }

    /// <summary>通过宿主代理交换数据库请求和对应动作的响应，通道错误保留中文诊断，取消直接传播。</summary>
    /// <typeparam name="T">当前代理操作的结果类型。</typeparam>
    /// <param name="action">宿主识别的动作名。</param>
    /// <param name="request">仅发往本次宿主通道的请求。</param>
    /// <param name="responseType">与该动作对应的源生成响应元数据。</param>
    /// <param name="cancellationToken">取消代理调用的令牌。</param>
    /// <returns>宿主返回的结果或包含错误信息的失败响应。</returns>
    private async Task<DatabaseProxyResponse<T>> InvokeDatabaseProxyAsync<T>(
        string action,
        DatabaseProxyRequest request,
        JsonTypeInfo<DatabaseProxyResponse<T>> responseType,
        CancellationToken cancellationToken)
    {
        string payloadJson = JsonSerializer.Serialize(request, DatabaseJson.DatabaseProxyRequest);
        try
        {
            string raw;
            if (DatabaseProxyInvoker is not null)
            {
                raw = await DatabaseProxyInvoker(action, payloadJson, cancellationToken);
            }
            else if (_browserRuntime is not null)
            {
                raw = await _browserRuntime.InvokeAsync<string>("artsReportHost.invokeDatabase", cancellationToken, action, payloadJson);
            }
            else
            {
                return new DatabaseProxyResponse<T>(false, default, "当前无浏览器或宿主通道，无法执行数据库代理操作。");
            }
            DatabaseProxyResponse<T>? parsed = JsonSerializer.Deserialize(raw, responseType);
            return parsed ?? new DatabaseProxyResponse<T>(false, default, "代理服务返回了空响应。");
        }
        catch (JSException error)
        {
            return new DatabaseProxyResponse<T>(false, default, error.Message);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new DatabaseProxyResponse<T>(false, default, error.Message);
        }
    }

    private static string MakeUniqueDataSourceName(string baseName, HashSet<string> existing)
    {
        string cleaned = string.IsNullOrWhiteSpace(baseName) ? "Table" : baseName.Trim();
        if (!existing.Contains(cleaned)) return cleaned;
        for (int index = 2; index < 1000; index++)
        {
            string candidate = $"{cleaned}_{index}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{cleaned}_{Guid.NewGuid():N}";
    }
}
