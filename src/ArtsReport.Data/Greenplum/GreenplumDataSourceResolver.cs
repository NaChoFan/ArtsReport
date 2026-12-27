using System.Data;
using System.Data.Common;
using ArtsReport.Core;

namespace ArtsReport.Data.Greenplum;

/// <summary>
/// 通过宿主提供的 PostgreSQL 兼容驱动执行已批准的 Greenplum 查询。应在该报表的解析器列表中置于通用 SQL 解析器之前。
/// 所有 SQL 源都先经过本解析器，未注册的查询会被拒绝，不回退执行模板 SQL。
/// </summary>
public sealed class GreenplumDataSourceResolver : IReportDataSourceResolver
{
    /// <summary>FRX 字典使用的 Greenplum 连接节点名。</summary>
    public const string ProviderName = "GreenplumDataConnection";

    private readonly DbProviderFactory _factory;
    private readonly Action<DbConnection> _configureConnection;
    private readonly Dictionary<string, GreenplumQuery> _queries = new(StringComparer.OrdinalIgnoreCase);
    private readonly SqlDataSourceResolver _sql = new();

    /// <summary>注册同一数据库内的受控查询。注册时不创建连接，也不读取任何模板连接字符串。</summary>
    /// <param name="factory">宿主注入的 PostgreSQL 兼容 ADO.NET 驱动工厂。</param>
    /// <param name="configureConnection">由宿主设置连接目标和认证方式。必须保持连接关闭，不接受模板提供的属性。</param>
    /// <param name="queries">宿主为此报表批准的非空查询清单，数据源名称必须唯一。</param>
    /// <exception cref="ArgumentException">工厂、配置器或清单为空，查询名称重复，或查询跨越多个数据库。</exception>
    public GreenplumDataSourceResolver(DbProviderFactory factory, Action<DbConnection> configureConnection,
        params GreenplumQuery[] queries)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(configureConnection);
        ArgumentNullException.ThrowIfNull(queries);
        if (queries.Length == 0) throw new ArgumentException("至少需要授权一个 Greenplum 查询。", nameof(queries));
        _factory = factory;
        _configureConnection = configureConnection;
        foreach (var query in queries)
        {
            ArgumentNullException.ThrowIfNull(query);
            if (query.DatabaseName != queries[0].DatabaseName || !_queries.TryAdd(query.SourceName, query))
                throw new ArgumentException("同一解析器仅支持单一数据库和不重复的数据源名称。", nameof(queries));
        }
    }

    /// <summary>获取或初始化宿主允许的单条命令最长执行时间，单位秒，必须大于零。模板不能将其改为无限制。</summary>
    public int MaximumCommandTimeout { get; init; } = 30;

    /// <summary>接管当前报表全部 SQL 请求，防止更改连接名后回退到通用 SQL 通道。</summary>
    /// <param name="dataSource">待选择解析器的数据源。</param>
    /// <returns>SQL 源返回真，具体的授权判断在执行前进行。</returns>
    public bool CanResolve(ReportDataSource dataSource) => dataSource.Kind == ReportDataSourceKind.Sql;

    /// <summary>核验模板后使用宿主计划副本执行。复用统一参数绑定、读取和连接释放，不执行模板表达式。</summary>
    /// <param name="dataSource">经统一数据服务选择的模板数据源。</param>
    /// <param name="options">包含连接提供程序、超时和宿主显式参数的本次运行设置。</param>
    /// <param name="cancellationToken">在创建连接、执行查询和读取各行时检查的取消令牌。</param>
    /// <returns>包含已批准列的报表数据表。</returns>
    /// <exception cref="ReportDataSourceException">连接、语句或参数不匹配，或者驱动未能执行查询。</exception>
    /// <exception cref="OperationCanceledException">本次查询已取消。</exception>
    public async Task<ReportDataTable> ResolveAsync(ReportDataSource dataSource, ReportDataResolveOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (options.ConnectionProvider != ProviderName || !_queries.TryGetValue(dataSource.Name, out var query) ||
            !query.Matches(dataSource))
            throw new ReportDataSourceException("Greenplum 连接、数据源或参数与宿主批准的查询不一致。");
        if (MaximumCommandTimeout <= 0 || options.CommandTimeout < 0)
            throw new ReportDataSourceException("Greenplum 查询超时设置无效。");

        // 不沿用模板连接、任意求值器或参数默认值。验证后执行内部副本，避免模板在等待期间改变查询。
        var execution = new ReportDataResolveOptions
        {
            ConnectionProvider = ProviderName,
            CreateDbConnection = _ => CreateConnection(query.DatabaseName),
            Parameters = options.HostParameters ?? options.Parameters,
            CommandTimeout = options.CommandTimeout is > 0 ? Math.Min(options.CommandTimeout.Value, MaximumCommandTimeout) : MaximumCommandTimeout,
        };
        try
        {
            return await _sql.ResolveAsync(query.CreateDataSource(), execution, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is DbException or InvalidOperationException or NotSupportedException or
                                      ArgumentException or TimeoutException or FormatException)
        {
            // 驱动异常可能带连接配置和原始过滤值，对外只提供不包含驱动原文的诊断。
            cancellationToken.ThrowIfCancellationRequested();
            throw new ReportDataSourceException("Greenplum 查询失败，请检查宿主连接配置、驱动兼容性和访问权限。");
        }
    }

    /// <summary>创建关闭状态的专用连接，并在打开之前核对宿主实际选择的数据库。任何配置失败均释放连接。</summary>
    /// <param name="databaseName">授权清单中唯一允许的数据库名。</param>
    /// <returns>由共用 SQL 解析器接管和释放的关闭连接。</returns>
    /// <exception cref="ReportDataSourceException">工厂未提供连接，配置后连接已打开或目标数据库不一致。</exception>
    private DbConnection CreateConnection(string databaseName)
    {
        var connection = _factory.CreateConnection() ?? throw new ReportDataSourceException("Greenplum 驱动未能创建连接。");
        try
        {
            _configureConnection(connection);
            if (connection.State != ConnectionState.Closed || connection.Database != databaseName)
                throw new ReportDataSourceException("Greenplum 连接必须保持关闭且使用宿主批准的数据库。");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
