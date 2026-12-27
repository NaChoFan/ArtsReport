using System.Data.Common;
using System.Runtime.CompilerServices;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Data.Database;
using ArtsReport.Data.Providers;

namespace ArtsReport.Integration;

public partial class Report
{
    // Native AOT 在编译期裁掉五种驱动的构造路径。业务方仍可显式注册兼容的工厂或直接提供连接。
    private readonly DatabaseProviderRegistry _databaseProviders = CreateRuntimeProviderRegistry();
    private bool _enableDatabaseConnections;

    /// <summary>独立的能力判断使原生编译器可以直接裁掉驱动入口，不受其他分部类的构造初始化影响。</summary>
    private static DatabaseProviderRegistry CreateRuntimeProviderRegistry()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported) return new DatabaseProviderRegistry();
        return BuiltInDatabaseProviders.CreateDefaultRegistry();
    }

    /// <summary>
    /// 获取或设置是否允许报表在准备阶段按模板 <see cref="ReportDocument.DataConnections"/> 自动建立数据库连接并执行 SQL 数据源。
    /// 出于安全默认关闭；仅对受信任模板显式开启，或通过 <see cref="CreateDbConnection"/> 注入受控连接工厂。
    /// </summary>
    public bool EnableDatabaseConnections
    {
        get { ThrowIfDisposed(); return _enableDatabaseConnections; }
        set { ThrowIfDisposed(); _enableDatabaseConnections = value; }
    }

    /// <summary>
    /// 获取当前报表实例使用的数据库提供程序注册表。常规运行时默认注册五种内置驱动，
    /// Native AOT 下初始为空，可注册兼容驱动或使用 <see cref="CreateDbConnection"/>。
    /// </summary>
    public DatabaseProviderRegistry DatabaseProviders
    {
        get { ThrowIfDisposed(); return _databaseProviders; }
    }

    /// <summary>
    /// 获取或设置宿主自定义的数据库连接创建回调；设置后优先于内置连接字符串创建逻辑，便于按逻辑连接名从宿主配置注入真实凭据。
    /// </summary>
    public Func<ReportDataSource, ReportDataConnection?, DbConnection>? CreateDbConnection { get; set; }

    /// <summary>测试指定数据库连接能否正常打开。</summary>
    /// <param name="providerName">提供程序名称（如 MsSqlDataConnection、MySqlDataConnection、PostgresDataConnection、SQLiteDataConnection、OracleDataConnection）。</param>
    /// <param name="connectionString">连接字符串。</param>
    /// <param name="commandTimeoutSeconds">可选超时秒数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>连接测试结果。</returns>
    public Task<DatabaseConnectionTestResult> TestDataConnectionAsync(
        string providerName,
        string connectionString,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return new DatabaseMetadataService(_databaseProviders).TestConnectionAsync(providerName, connectionString, commandTimeoutSeconds, cancellationToken);
    }

    /// <summary>列出目标数据库中的所有用户表与视图。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <param name="connectionString">连接字符串。</param>
    /// <param name="commandTimeoutSeconds">可选超时秒数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>表与视图列表。</returns>
    public Task<IReadOnlyList<DatabaseTableInfo>> ListDataConnectionTablesAsync(
        string providerName,
        string connectionString,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return new DatabaseMetadataService(_databaseProviders).ListTablesAsync(providerName, connectionString, commandTimeoutSeconds, cancellationToken);
    }

    /// <summary>查询目标数据库指定表的列架构。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <param name="connectionString">连接字符串。</param>
    /// <param name="schema">可选架构名。</param>
    /// <param name="tableName">表或视图名。</param>
    /// <param name="commandTimeoutSeconds">可选超时秒数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>列架构集合。</returns>
    public Task<IReadOnlyList<DatabaseColumnInfo>> ListDataConnectionColumnsAsync(
        string providerName,
        string connectionString,
        string? schema,
        string tableName,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return new DatabaseMetadataService(_databaseProviders).ListColumnsAsync(providerName, connectionString, schema, tableName, commandTimeoutSeconds, cancellationToken);
    }

    /// <summary>执行受限 SQL 试运行预览，返回提取的列架构与样本数据行。</summary>
    /// <param name="request">预览请求参数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>查询预览结果。</returns>
    public Task<DatabaseQueryPreviewResult> PreviewSqlQueryAsync(
        DatabaseQueryPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return new DatabaseMetadataService(_databaseProviders).PreviewQueryAsync(request, cancellationToken);
    }

    /// <summary>供桌面设计器宿主消息桥调用，统一分发 test / tables / columns / preview 数据库动作。</summary>
    /// <param name="action">动作名称。</param>
    /// <param name="payloadJson">请求 JSON 载荷。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>统一 JSON 响应。</returns>
    public Task<string> ExecuteDatabaseActionAsync(string action, string payloadJson, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        DatabaseActionDispatcher dispatcher = new(new DatabaseMetadataService(_databaseProviders));
        return dispatcher.DispatchJsonAsync(action, payloadJson, cancellationToken);
    }

    private Func<ReportDataSource, DbConnection>? BuildRuntimeDbConnectionFactory(ReportDocument owner, ReportParameterBag parameters)
    {
        Func<ReportDataSource, ReportDataConnection?, DbConnection>? custom = CreateDbConnection;
        if (custom is not null)
        {
            return dataSource =>
            {
                ReportDataConnection? connection = FindMatchingConnection(owner, dataSource);
                return custom(dataSource, connection);
            };
        }

        if (!_enableDatabaseConnections) return null;

        return dataSource =>
        {
            ReportDataConnection connection = FindMatchingConnection(owner, dataSource)
                ?? throw new ReportDataSourceException($"SQL 数据源「{dataSource.Name}」未关联有效的数据连接（ConnectionName：{dataSource.ConnectionName}）。");
            if (!connection.Enabled)
                throw new ReportDataSourceException($"SQL 数据源「{dataSource.Name}」引用的数据连接「{connection.Name}」已禁用。");

            string connectionString = ResolveConnectionString(connection, parameters);
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ReportDataSourceException($"数据连接「{connection.Name}」未配置连接字符串，请填写连接字符串或通过 ConnectionStringExpression / CreateDbConnection 提供。");

            IDatabaseProviderFactory factory = _databaseProviders.GetRequired(connection.Provider);
            return factory.CreateConnection(connectionString);
        };
    }

    private static ReportDataConnection? FindMatchingConnection(ReportDocument owner, ReportDataSource dataSource)
    {
        if (!string.IsNullOrWhiteSpace(dataSource.ConnectionName))
        {
            return owner.DataConnections.FirstOrDefault(item =>
                string.Equals(item.Name, dataSource.ConnectionName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.ReferenceName, dataSource.ConnectionName, StringComparison.OrdinalIgnoreCase));
        }

        return owner.DataConnections.Count == 1 ? owner.DataConnections[0] : null;
    }

    private static string ResolveConnectionString(ReportDataConnection connection, ReportParameterBag parameters)
    {
        if (!string.IsNullOrWhiteSpace(connection.ConnectionStringExpression))
        {
            string expr = connection.ConnectionStringExpression.Trim();
            if (expr.StartsWith('[') && expr.EndsWith(']')) expr = expr[1..^1].Trim();
            const string prefix = "Parameters.";
            string paramName = expr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? expr[prefix.Length..] : expr;
            if (parameters.TryGet(paramName, out object? resolved) && resolved is not null)
            {
                string? text = Convert.ToString(resolved);
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
            }
        }
        return connection.ConnectionString?.Trim() ?? string.Empty;
    }
}
