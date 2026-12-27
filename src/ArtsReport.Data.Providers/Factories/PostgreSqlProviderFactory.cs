using System.Data.Common;
using ArtsReport.Data.Database;
using Npgsql;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 PostgreSQL 数据库连接创建与元数据方言适配。
/// </summary>
public sealed class PostgreSqlProviderFactory : IDatabaseProviderFactory
{
    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.PostgreSql;

    /// <inheritdoc />
    public string ProviderName => "PostgresDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);

    /// <inheritdoc />
    public string BuildListTablesSql() => """
        SELECT table_schema, table_name, table_type
        FROM information_schema.tables
        WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
          AND table_type IN ('BASE TABLE', 'VIEW')
        ORDER BY table_type, table_schema, table_name
        """;

    /// <inheritdoc />
    public (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildListColumnsSql(string? schema, string tableName)
    {
        Dictionary<string, object?> parameters = new()
        {
            ["@tableName"] = tableName,
            ["@schemaName"] = string.IsNullOrWhiteSpace(schema) ? "public" : schema.Trim(),
        };
        const string sql = """
            SELECT column_name, data_type, is_nullable
            FROM information_schema.columns
            WHERE table_schema = @schemaName AND table_name = @tableName
            ORDER BY ordinal_position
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
