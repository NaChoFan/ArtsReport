using System.Data.Common;
using ArtsReport.Data.Database;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供 MySQL / MariaDB 数据库连接创建与元数据方言适配。
/// </summary>
/// <param name="createConnection">宿主提供的工厂，每次返回一个新的未打开连接。</param>
public sealed class MySqlProviderFactory(Func<string, DbConnection> createConnection) : IDatabaseProviderFactory
{
    private readonly Func<string, DbConnection> _createConnection = createConnection ?? throw new ArgumentNullException(nameof(createConnection));

    /// <summary>使用宿主在 ADO.NET 中显式注册的 <c>MySqlConnector</c> 工厂。</summary>
    public MySqlProviderFactory() : this(static value => RegisteredConnection.Create("MySqlConnector", value)) { }

    /// <inheritdoc />
    public DatabaseProviderKind Kind => DatabaseProviderKind.MySql;

    /// <inheritdoc />
    public string ProviderName => "MySqlDataConnection";

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => _createConnection(connectionString);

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
