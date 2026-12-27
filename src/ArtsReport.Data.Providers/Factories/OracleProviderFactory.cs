using System.Data.Common;
using ArtsReport.Data.Database;
using Oracle.ManagedDataAccess.Client;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 Oracle（纯托管 ODP.NET）数据库连接创建与元数据方言适配。
/// </summary>
public sealed class OracleProviderFactory : IDatabaseProviderFactory
{
    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.Oracle;

    /// <inheritdoc />
    public string ProviderName => "OracleDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new OracleConnection(connectionString);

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
