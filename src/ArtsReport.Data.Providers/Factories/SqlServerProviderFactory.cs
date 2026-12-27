using System.Data.Common;
using ArtsReport.Data.Database;
using Microsoft.Data.SqlClient;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 Microsoft SQL Server 数据库连接创建与元数据方言适配。
/// </summary>
public sealed class SqlServerProviderFactory : IDatabaseProviderFactory
{
    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.SqlServer;

    /// <inheritdoc />
    public string ProviderName => "MsSqlDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new SqlConnection(connectionString);

    /// <inheritdoc />
    public string BuildListTablesSql() => """
        SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE
        FROM INFORMATION_SCHEMA.TABLES
        WHERE TABLE_TYPE IN ('BASE TABLE', 'VIEW')
        ORDER BY TABLE_TYPE, TABLE_SCHEMA, TABLE_NAME
        """;

    /// <inheritdoc />
    public (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildListColumnsSql(string? schema, string tableName)
    {
        Dictionary<string, object?> parameters = new()
        {
            ["@tableName"] = tableName,
            ["@schemaName"] = string.IsNullOrWhiteSpace(schema) ? "dbo" : schema.Trim(),
        };
        const string sql = """
            SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @schemaName AND TABLE_NAME = @tableName
            ORDER BY ORDINAL_POSITION
            """;
        return (sql, parameters);
    }

    /// <inheritdoc />
    public string QuoteIdentifier(string identifier) => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

    /// <inheritdoc />
    public string BuildDefaultSelectSql(string? schema, string tableName)
    {
        string target = string.IsNullOrWhiteSpace(schema)
            ? QuoteIdentifier(tableName)
            : $"{QuoteIdentifier(schema.Trim())}.{QuoteIdentifier(tableName)}";
        return $"SELECT * FROM {target}";
    }
}
