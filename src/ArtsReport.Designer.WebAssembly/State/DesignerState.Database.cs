using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using ArtsReport.Core;
using ArtsReport.Data.Database;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 提供设计器中数据连接测试、库表架构浏览、批量导入 SQL 数据源以及 SQL 试运行预览数据灌入能力。
/// </summary>
public sealed partial class DesignerState
{
    private static readonly JsonSerializerOptions DatabaseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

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
        DatabaseProxyResponse<DatabaseConnectionTestResult> response =
            await InvokeDatabaseProxyAsync<DatabaseConnectionTestResult>("test", request, cancellationToken);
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
        DatabaseProxyResponse<List<DatabaseTableInfo>> response =
            await InvokeDatabaseProxyAsync<List<DatabaseTableInfo>>("tables", request, cancellationToken);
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
        DatabaseProxyResponse<DatabaseColumnsResponse> response =
            await InvokeDatabaseProxyAsync<DatabaseColumnsResponse>("columns", request, cancellationToken);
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
        ReportDataConnection connection = ResolveConnectionForDataSource(source)
            ?? throw new InvalidOperationException($"请先为数据源“{source.Name}”选择一个有效的数据连接。");

        Dictionary<string, object?> paramValues = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportParameter reportParam in Report.Parameters.Where(p => !string.IsNullOrWhiteSpace(p.Name)))
            paramValues[reportParam.Name] = reportParam.DefaultValue;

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
        DatabaseProxyResponse<DatabaseQueryPreviewResult> response =
            await InvokeDatabaseProxyAsync<DatabaseQueryPreviewResult>("preview", request, cancellationToken);
        if (!response.Success || response.Data is null)
            throw new InvalidOperationException(response.Error ?? "执行 SQL 预览失败。");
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

        JsonObject tablesNode = new();
        foreach (ReportDataSource enabled in Report.DataSources.Where(item => item.Enabled))
        {
            if (ReferenceEquals(enabled, source) || string.Equals(enabled.Name, source.Name, StringComparison.OrdinalIgnoreCase))
            {
                JsonArray rowsArray = new();
                foreach (Dictionary<string, object?> row in preview.Rows)
                {
                    JsonObject rowObj = new();
                    foreach (KeyValuePair<string, object?> entry in row)
                        rowObj[entry.Key] = entry.Value is null ? null : JsonSerializer.SerializeToNode(entry.Value, DatabaseJsonOptions);
                    rowsArray.Add(rowObj);
                }
                tablesNode[enabled.Name] = rowsArray;
            }
            else
            {
                tablesNode[enabled.Name] = new JsonArray();
            }
        }

        JsonObject envelope = new()
        {
            ["version"] = 1,
            ["dataSources"] = tablesNode,
            ["parameters"] = new JsonObject(),
        };
        string json = envelope.ToJsonString(DatabaseJsonOptions);
        bool applied = await ApplyPreviewDataAsync(json);
        if (applied)
            StatusMessage = $"已将「{source.Name}」的 {preview.Rows.Count} 行真实查询结果加载为设计器预览数据，按 F5 即可预览。";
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

    private async Task<DatabaseProxyResponse<T>> InvokeDatabaseProxyAsync<T>(
        string action,
        DatabaseProxyRequest request,
        CancellationToken cancellationToken)
    {
        string payloadJson = JsonSerializer.Serialize(request, DatabaseJsonOptions);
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
            DatabaseProxyResponse<T>? parsed = JsonSerializer.Deserialize<DatabaseProxyResponse<T>>(raw, DatabaseJsonOptions);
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
