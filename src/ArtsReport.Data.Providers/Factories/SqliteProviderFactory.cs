using System.Data.Common;
using ArtsReport.Data.Database;
using Microsoft.Data.Sqlite;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 SQLite 数据库连接创建与元数据方言适配。
/// </summary>
public sealed class SqliteProviderFactory : IDatabaseProviderFactory
{
    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.Sqlite;

    /// <inheritdoc />
    public string ProviderName => "SQLiteDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new SqliteConnection(connectionString);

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
