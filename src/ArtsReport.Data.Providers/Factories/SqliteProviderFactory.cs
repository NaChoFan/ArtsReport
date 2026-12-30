using System.Data.Common;
using ArtsReport.Data.Database;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 SQLite 数据库连接创建与元数据方言适配。
/// </summary>
/// <param name="createConnection">宿主提供的工厂，每次返回一个新的未打开连接。</param>
public sealed class SqliteProviderFactory(Func<string, DbConnection> createConnection) : IDatabaseProviderFactory
{
    private readonly Func<string, DbConnection> _createConnection = createConnection ?? throw new ArgumentNullException(nameof(createConnection));

    /// <summary>使用宿主在 ADO.NET 中显式注册的 <c>Microsoft.Data.Sqlite</c> 工厂。</summary>
    public SqliteProviderFactory() : this(static value => RegisteredConnection.Create("Microsoft.Data.Sqlite", value)) { }

    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.Sqlite;

    /// <inheritdoc />
    public string ProviderName => "SQLiteDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => _createConnection(connectionString);

    /// <inheritdoc />
    public string BuildListTablesSql() => """
        SELECT '' AS table_schema, name AS table_name, CASE WHEN type = 'view' THEN 'VIEW' ELSE 'BASE TABLE' END AS table_type
        FROM sqlite_master
        WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%'
        ORDER BY type, name
        """;

    /// <inheritdoc />
    public (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildListColumnsSql(string? schema, string tableName)
    {
        string escaped = tableName.Replace("'", "''", StringComparison.Ordinal);
        return ($"PRAGMA table_info('{escaped}')", new Dictionary<string, object?>());
    }

    /// <inheritdoc />
    public string QuoteIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <inheritdoc />
    public string BuildDefaultSelectSql(string? schema, string tableName) => $"SELECT * FROM {QuoteIdentifier(tableName)}";
}
