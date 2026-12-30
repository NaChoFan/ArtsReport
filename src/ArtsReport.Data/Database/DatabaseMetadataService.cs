using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data.Database;

/// <summary>
/// 表示一次受限 SQL 试运行预览的请求参数。
/// </summary>
public sealed class DatabaseQueryPreviewRequest
{
    /// <summary>获取或设置模板提供程序名称（例如 MsSqlDataConnection、MySqlDataConnection 等）。</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>获取或设置数据库连接字符串。</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>获取或设置要执行的 SQL 语句或存储过程名；为空且指定了 <see cref="TableName"/> 时自动生成默认查询。</summary>
    public string? Query { get; set; }

    /// <summary>获取或设置可选架构名称（未提供 SQL 时用于默认全表预览）。</summary>
    public string? Schema { get; set; }

    /// <summary>获取或设置可选表或视图名称（未提供 SQL 时用于默认全表预览）。</summary>
    public string? TableName { get; set; }

    /// <summary>获取或设置是否为存储过程。</summary>
    public bool IsStoredProcedure { get; set; }

    /// <summary>获取或设置查询参数定义列表。</summary>
    public IReadOnlyList<ReportDataParameter> Parameters { get; set; } = [];

    /// <summary>获取或设置运行时参数值字典（用于解析 [Parameters.xxx] 表达式）。</summary>
    public IReadOnlyDictionary<string, object?>? ParameterValues { get; set; }

    /// <summary>获取或设置最多返回的样本行数（范围 1 到 200，默认 50）。</summary>
    public int MaxRows { get; set; } = 50;

    /// <summary>获取或设置命令超时秒数（默认 15 秒）。</summary>
    public int? CommandTimeout { get; set; }
}

/// <summary>
/// 基于 <see cref="DatabaseProviderRegistry"/> 提供五大关系型数据库的连接测试、库表浏览、列架构读取与受限预览服务。
/// </summary>
public sealed class DatabaseMetadataService
{
    /// <summary>单次预览允许读取的最大样本行数。</summary>
    public const int AbsoluteMaxPreviewRows = 200;

    /// <summary>默认命令超时秒数。</summary>
    public const int DefaultCommandTimeoutSeconds = 15;

    private readonly DatabaseProviderRegistry _registry;

    /// <summary>初始化 <see cref="DatabaseMetadataService"/> 实例。</summary>
    /// <param name="registry">数据库提供程序注册表。</param>
    public DatabaseMetadataService(DatabaseProviderRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    /// <summary>返回当前宿主注册表中已注册并向设计器公开的数据库驱动清单。</summary>
    /// <returns>按数据库种类排序的驱动信息列表。</returns>
    public IReadOnlyList<DatabaseProviderInfo> ListProviders()
    {
        return _registry.GetRegisteredFactories()
            .Select(factory =>
            {
                DatabaseProviderDescriptor descriptor = DatabaseProviderCatalog.GetDescriptor(factory.Kind);
                string providerName = string.IsNullOrWhiteSpace(factory.ProviderName)
                    ? descriptor.ProviderName
                    : factory.ProviderName.Trim();
                string displayName = string.Equals(providerName, "GreenplumDataConnection", StringComparison.OrdinalIgnoreCase)
                    ? "Greenplum"
                    : descriptor.DisplayName;
                return new DatabaseProviderInfo(
                    providerName,
                    displayName,
                    factory.Kind,
                    descriptor.DefaultPort,
                    descriptor.ConnectionStringExample);
            })
            .ToArray();
    }

    /// <summary>测试目标数据库连接能否正常打开，并返回数据库版本与耗时。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <param name="connectionString">连接字符串。</param>
    /// <param name="commandTimeoutSeconds">可选超时秒数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>连接测试结果。</returns>
    public async Task<DatabaseConnectionTestResult> TestConnectionAsync(
        string? providerName,
        string? connectionString,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            IDatabaseProviderFactory factory = _registry.GetRequired(providerName);
            string normalizedConnectionString = RequireConnectionString(connectionString);
            ValidateTimeout(commandTimeoutSeconds);

            await using DbConnection connection = factory.CreateConnection(normalizedConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            string version = SafeReadServerVersion(connection);
            watch.Stop();

            string display = DatabaseProviderCatalog.GetDescriptor(factory.Kind).DisplayName;
            string versionSuffix = string.IsNullOrWhiteSpace(version) ? string.Empty : $"（版本：{version}）";
            return new DatabaseConnectionTestResult(
                true,
                factory.ProviderName,
                version,
                watch.ElapsedMilliseconds,
                $"连接 {display} 成功{versionSuffix}，耗时 {watch.ElapsedMilliseconds} ms。");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            watch.Stop();
            return new DatabaseConnectionTestResult(
                false,
                providerName?.Trim() ?? string.Empty,
                string.Empty,
                watch.ElapsedMilliseconds,
                $"连接失败：{error.Message}");
        }
    }

    /// <summary>列出目标数据库中可访问的用户表与视图清单。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <param name="connectionString">连接字符串。</param>
    /// <param name="commandTimeoutSeconds">可选超时秒数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>按架构与名称排序的表/视图集合。</returns>
    public async Task<IReadOnlyList<DatabaseTableInfo>> ListTablesAsync(
        string? providerName,
        string? connectionString,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        IDatabaseProviderFactory factory = _registry.GetRequired(providerName);
        string normalizedConnectionString = RequireConnectionString(connectionString);
        int timeout = NormalizeTimeout(commandTimeoutSeconds);

        await using DbConnection connection = factory.CreateConnection(normalizedConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = factory.BuildListTablesSql();
        command.CommandTimeout = timeout;

        List<DatabaseTableInfo> tables = [];
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string schema = reader.FieldCount > 0 && !reader.IsDBNull(0) ? Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty : string.Empty;
            string name = reader.FieldCount > 1 && !reader.IsDBNull(1) ? Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty : string.Empty;
            string rawKind = reader.FieldCount > 2 && !reader.IsDBNull(2) ? Convert.ToString(reader.GetValue(2), CultureInfo.InvariantCulture)?.Trim() ?? "Table" : "Table";
            if (string.IsNullOrWhiteSpace(name)) continue;

            string kind = rawKind.Contains("VIEW", StringComparison.OrdinalIgnoreCase) ? "View" : "Table";
            string qualified = string.IsNullOrWhiteSpace(schema) ? name : $"{schema}.{name}";
            tables.Add(new DatabaseTableInfo(schema, name, kind, qualified));
        }

        return tables
            .OrderBy(item => item.Kind, StringComparer.Ordinal)
            .ThenBy(item => item.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>获取指定表或视图的完整列架构信息。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <param name="connectionString">连接字符串。</param>
    /// <param name="schema">可选架构名。</param>
    /// <param name="tableName">表或视图名称。</param>
    /// <param name="commandTimeoutSeconds">可选超时秒数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>按列顺序排列的列架构集合。</returns>
    public async Task<IReadOnlyList<DatabaseColumnInfo>> ListColumnsAsync(
        string? providerName,
        string? connectionString,
        string? schema,
        string tableName,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ReportDataSourceException("请指定要查询列架构的表或视图名称。");

        IDatabaseProviderFactory factory = _registry.GetRequired(providerName);
        string normalizedConnectionString = RequireConnectionString(connectionString);
        int timeout = NormalizeTimeout(commandTimeoutSeconds);

        await using DbConnection connection = factory.CreateConnection(normalizedConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        (string sql, IReadOnlyDictionary<string, object?> parameters) = factory.BuildListColumnsSql(schema, tableName.Trim());
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = timeout;
        foreach (KeyValuePair<string, object?> entry in parameters)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = entry.Key;
            parameter.Value = entry.Value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }

        List<DatabaseColumnInfo> columns = [];
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (factory.Kind == DatabaseProviderKind.Sqlite)
        {
            // PRAGMA table_info 返回列：cid, name, type, notnull, dflt_value, pk
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                string colName = reader.IsDBNull(1) ? string.Empty : Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(colName)) continue;
                string nativeType = reader.IsDBNull(2) ? "TEXT" : Convert.ToString(reader.GetValue(2), CultureInfo.InvariantCulture)?.Trim() ?? "TEXT";
                bool notNull = !reader.IsDBNull(3) && Convert.ToInt32(reader.GetValue(3), CultureInfo.InvariantCulture) != 0;
                columns.Add(new DatabaseColumnInfo(colName, nativeType, factory.MapClrTypeName(nativeType), !notNull));
            }
        }
        else
        {
            // 标准查询约定返回：ColumnName, NativeType, IsNullable
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                string colName = reader.FieldCount > 0 && !reader.IsDBNull(0) ? Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)?.Trim() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(colName)) continue;
                string nativeType = reader.FieldCount > 1 && !reader.IsDBNull(1) ? Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture)?.Trim() ?? "VARCHAR" : "VARCHAR";
                string nullableText = reader.FieldCount > 2 && !reader.IsDBNull(2) ? Convert.ToString(reader.GetValue(2), CultureInfo.InvariantCulture)?.Trim() ?? "YES" : "YES";
                bool isNullable = nullableText.Equals("YES", StringComparison.OrdinalIgnoreCase)
                    || nullableText.Equals("Y", StringComparison.OrdinalIgnoreCase)
                    || nullableText.Equals("TRUE", StringComparison.OrdinalIgnoreCase)
                    || nullableText == "1";
                columns.Add(new DatabaseColumnInfo(colName, nativeType, factory.MapClrTypeName(nativeType), isNullable));
            }
        }

        return columns;
    }

    /// <summary>执行受限 SQL 或表预览查询，提取结果集列架构并最多返回指定行数的样本数据。</summary>
    /// <param name="request">预览请求参数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含列架构与样本行的预览结果。</returns>
    public async Task<DatabaseQueryPreviewResult> PreviewQueryAsync(
        DatabaseQueryPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        IDatabaseProviderFactory factory = _registry.GetRequired(request.Provider);
        string normalizedConnectionString = RequireConnectionString(request.ConnectionString);
        int timeout = NormalizeTimeout(request.CommandTimeout);
        int maxRows = Math.Clamp(request.MaxRows <= 0 ? 50 : request.MaxRows, 1, AbsoluteMaxPreviewRows);

        string sql = !string.IsNullOrWhiteSpace(request.Query)
            ? request.Query.Trim()
            : !string.IsNullOrWhiteSpace(request.TableName)
                ? factory.BuildDefaultSelectSql(request.Schema, request.TableName.Trim())
                : throw new ReportDataSourceException("请填写 SQL 查询语句或指定要预览的表名。");

        Stopwatch watch = Stopwatch.StartNew();
        await using DbConnection connection = factory.CreateConnection(normalizedConnectionString);
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandType = request.IsStoredProcedure ? CommandType.StoredProcedure : CommandType.Text;
        command.CommandTimeout = timeout;

        if (request.Parameters.Count > 0)
        {
            ReportDataSource tempSource = new()
            {
                Name = request.TableName ?? "PreviewQuery",
                Kind = ReportDataSourceKind.Sql,
                Query = sql,
                IsStoredProcedure = request.IsStoredProcedure,
                Parameters = request.Parameters.ToList(),
            };
            ReportDataResolveOptions bindOptions = new()
            {
                ConnectionProvider = factory.ProviderName,
                CommandTimeout = timeout,
            };
            if (request.ParameterValues is not null)
            {
                foreach (KeyValuePair<string, object?> entry in request.ParameterValues)
                    bindOptions.Parameters.Set(entry.Key, ReadPreviewParameter(entry.Value));
            }
            SqlParameterBinder.Bind(command, tempSource, bindOptions);
        }

        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        List<DatabaseColumnInfo> columns = ExtractColumns(reader, factory);
        List<Dictionary<string, object?>> rows = [];
        bool truncated = false;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count >= maxRows)
            {
                truncated = true;
                break;
            }
            Dictionary<string, object?> row = new(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < reader.FieldCount; index++)
            {
                string colName = GetSafeColumnName(reader, index);
                row[colName] = reader.IsDBNull(index) ? null : NormalizePreviewScalar(reader.GetValue(index));
            }
            rows.Add(row);
        }

        watch.Stop();
        return new DatabaseQueryPreviewResult(columns, rows, truncated, watch.ElapsedMilliseconds);
    }

    /// <summary>按指定数据库方言生成某张表的默认 SELECT 查询文本。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <param name="schema">可选架构名称。</param>
    /// <param name="tableName">表或视图名称。</param>
    /// <returns>标准 SELECT SQL。</returns>
    public string BuildDefaultSelectSql(string? providerName, string? schema, string tableName)
    {
        IDatabaseProviderFactory factory = _registry.GetRequired(providerName);
        return factory.BuildDefaultSelectSql(schema, tableName);
    }

    private static List<DatabaseColumnInfo> ExtractColumns(DbDataReader reader, IDatabaseProviderFactory factory)
    {
        List<DatabaseColumnInfo> columns = [];
        HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < reader.FieldCount; index++)
        {
            string rawName = GetSafeColumnName(reader, index);
            string uniqueName = rawName;
            int suffix = 2;
            while (!usedNames.Add(uniqueName)) uniqueName = $"{rawName}_{suffix++}";

            string nativeType = SafeGetDataTypeName(reader, index);
            Type? fieldType = SafeGetFieldType(reader, index);
            string clrType = fieldType is not null && fieldType != typeof(object)
                ? NormalizeClrTypeName(fieldType)
                : factory.MapClrTypeName(nativeType);
            columns.Add(new DatabaseColumnInfo(uniqueName, nativeType, clrType, true));
        }
        return columns;
    }

    private static string GetSafeColumnName(DbDataReader reader, int index)
    {
        string? name = reader.GetName(index);
        return string.IsNullOrWhiteSpace(name) ? $"Column{index + 1}" : name.Trim();
    }

    private static string SafeGetDataTypeName(DbDataReader reader, int index)
    {
        try { return reader.GetDataTypeName(index) ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static Type? SafeGetFieldType(DbDataReader reader, int index)
    {
        try { return reader.GetFieldType(index); }
        catch { return null; }
    }

    private static string NormalizeClrTypeName(Type type)
    {
        Type effective = Nullable.GetUnderlyingType(type) ?? type;
        if (effective == typeof(byte[])) return "System.Byte[]";
        return effective.FullName ?? "System.String";
    }

    /// <summary>解开代理请求中的 JSON 标量，让 SQL 绑定器统一按声明类型转换，保留直接调用时的 CLR 类型。</summary>
    /// <param name="value">宿主传入的参数值，代理请求使用 JsonElement 承载。</param>
    /// <returns>待绑定的标量。数字保留原始十进制文本，避免大整数和金额经过浮点转换。</returns>
    /// <exception cref="ReportDataSourceException">传入数组、对象或未定义值，不回显其内容。</exception>
    private static object? ReadPreviewParameter(object? value)
    {
        if (value is not JsonElement element) return value;
        return element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True or JsonValueKind.False => element.GetBoolean(),
            _ => throw new ReportDataSourceException("SQL 预览参数必须是标量或空值。"),
        };
    }

    private static object? NormalizePreviewScalar(object value) => value switch
    {
        DBNull => null,
        string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        TimeSpan ts => ts.ToString("c", CultureInfo.InvariantCulture),
        Guid g => g.ToString("D"),
        byte[] bytes => Convert.ToBase64String(bytes),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private static string SafeReadServerVersion(DbConnection connection)
    {
        try { return connection.ServerVersion ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static string RequireConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new ReportDataSourceException("连接字符串不能为空，请先填写数据库连接信息。");
        return connectionString.Trim();
    }

    private static void ValidateTimeout(int? timeoutSeconds)
    {
        if (timeoutSeconds is < 0)
            throw new ReportDataSourceException("命令超时秒数不能为负数。");
    }

    private static int NormalizeTimeout(int? timeoutSeconds)
    {
        ValidateTimeout(timeoutSeconds);
        return timeoutSeconds is > 0 ? timeoutSeconds.Value : DefaultCommandTimeoutSeconds;
    }
}
