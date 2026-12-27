using System.Data.Common;
using ArtsReport.Data.Database;
using MySqlConnector;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 MySQL / MariaDB 数据库连接创建与元数据方言适配。
/// </summary>
public sealed class MySqlProviderFactory : IDatabaseProviderFactory
{
    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.MySql;

    /// <inheritdoc />
    public string ProviderName => "MySqlDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new MySqlConnection(connectionString);

    /// <inheritdoc />
    public string BuildListTablesSql() => """
        SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE
        FROM INFORMATION_SCHEMA.TABLES
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE IN ('BASE TABLE', 'VIEW')
        ORDER BY TABLE_TYPE, TABLE_NAME
        """;

    /// <inheritdoc />
    public (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildListColumnsSql(string? schema, string tableName)
    {
        Dictionary<string, object?> parameters = new() { ["@tableName"] = tableName };
        string sql;
        if (string.IsNullOrWhiteSpace(schema))
        {
            sql = """
                SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @tableName
                ORDER BY ORDINAL_POSITION
                """;
        }
        else
        {
            parameters["@schemaName"] = schema.Trim();
            sql = """
                SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = @schemaName AND TABLE_NAME = @tableName
                ORDER BY ORDINAL_POSITION
                """;
        }
        return (sql, parameters);
    }

    /// <inheritdoc />
    public string QuoteIdentifier(string identifier) => $"`{identifier.Replace("`", "``", StringComparison.Ordinal)}`";

    /// <inheritdoc />
    public string BuildDefaultSelectSql(string? schema, string tableName)
    {
        string target = string.IsNullOrWhiteSpace(schema)
            ? QuoteIdentifier(tableName)
            : $"{QuoteIdentifier(schema.Trim())}.{QuoteIdentifier(tableName)}";
        return $"SELECT * FROM {target}";
    }
}
