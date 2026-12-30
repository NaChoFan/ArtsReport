using System.Data.Common;
using ArtsReport.Data.Database;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 Oracle（纯托管 ODP.NET）数据库连接创建与元数据方言适配。
/// </summary>
/// <param name="createConnection">宿主提供的工厂，每次返回一个新的未打开连接。</param>
public sealed class OracleProviderFactory(Func<string, DbConnection> createConnection) : IDatabaseProviderFactory
{
    private readonly Func<string, DbConnection> _createConnection = createConnection ?? throw new ArgumentNullException(nameof(createConnection));

    /// <summary>使用宿主在 ADO.NET 中显式注册的 <c>Oracle.ManagedDataAccess.Client</c> 工厂。</summary>
    public OracleProviderFactory() : this(static value => RegisteredConnection.Create("Oracle.ManagedDataAccess.Client", value)) { }

    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.Oracle;

    /// <inheritdoc />
    public string ProviderName => "OracleDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => _createConnection(connectionString);

    /// <inheritdoc />
    public string BuildListTablesSql() => """
        SELECT USER AS TABLE_SCHEMA, TABLE_NAME, 'BASE TABLE' AS TABLE_TYPE FROM USER_TABLES
        UNION ALL
        SELECT USER AS TABLE_SCHEMA, VIEW_NAME AS TABLE_NAME, 'VIEW' AS TABLE_TYPE FROM USER_VIEWS
        ORDER BY TABLE_TYPE, TABLE_NAME
        """;

    /// <inheritdoc />
    public (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildListColumnsSql(string? schema, string tableName)
    {
        Dictionary<string, object?> parameters = new() { ["tableName"] = tableName };
        const string sql = """
            SELECT COLUMN_NAME, DATA_TYPE, NULLABLE
            FROM USER_TAB_COLUMNS
            WHERE TABLE_NAME = :tableName
            ORDER BY COLUMN_ID
            """;
        return (sql, parameters);
    }

    /// <inheritdoc />
    public string QuoteIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <inheritdoc />
    public string BuildDefaultSelectSql(string? schema, string tableName)
    {
        string target = string.IsNullOrWhiteSpace(schema)
            ? QuoteIdentifier(tableName)
            : $"{QuoteIdentifier(schema.Trim())}.{QuoteIdentifier(tableName)}";
        return $"SELECT * FROM {target}";
    }
}
