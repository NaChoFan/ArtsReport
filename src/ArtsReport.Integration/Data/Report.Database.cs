using System.Data.Common;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Data.Database;

namespace ArtsReport.Integration;

public partial class Report
{
    private readonly DatabaseProviderRegistry _databaseProviders = new();
    private bool _enableDatabaseConnections;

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
    /// 获取当前报表实例独立的数据库注册表，初始为空。宿主按需注册连接工厂以支持设计器元数据操作。
    /// 按模板连接执行 SQL 还需开启 <see cref="EnableDatabaseConnections"/>。
    /// </summary>
    public DatabaseProviderRegistry DatabaseProviders
    {
        get { ThrowIfDisposed(); return _databaseProviders; }
    }

    /// <summary>
    /// 获取或设置运行期 SQL 连接工厂。设置后优先于模板连接，宿主可按逻辑名称从自己的配置创建连接。
    /// 每次须返回新的未打开连接，报表负责打开和释放。此回调不授权设计器浏览数据库。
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

    /// <summary>返回当前报表实例注册的数据库驱动信息列表，供集成方或设计器展示可选驱动。</summary>
    /// <returns>已注册的数据库驱动清单。</returns>
    public IReadOnlyList<DatabaseProviderInfo> ListRegisteredDatabaseProviders()
    {
        ThrowIfDisposed();
        return new DatabaseMetadataService(_databaseProviders).ListProviders();
    }

    /// <summary>供桌面设计器宿主消息桥调用，统一分发 providers / test / tables / columns / preview 数据库动作。</summary>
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
