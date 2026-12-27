namespace ArtsReport.Data.Database;

/// <summary>
/// 表示内置支持的关系型数据库种类。
/// </summary>
public enum DatabaseProviderKind
{
    /// <summary>Microsoft SQL Server。</summary>
    SqlServer = 1,

    /// <summary>MySQL / MariaDB。</summary>
    MySql = 2,

    /// <summary>PostgreSQL。</summary>
    PostgreSql = 3,

    /// <summary>SQLite 文件或内存数据库。</summary>
    Sqlite = 4,

    /// <summary>Oracle 数据库。</summary>
    Oracle = 5,
}

/// <summary>
/// 描述一种受支持数据库的静态展示与 FastReport 提供程序名称映射。
/// </summary>
/// <param name="Kind">数据库种类。</param>
/// <param name="DisplayName">面向用户的中文/标准显示名称。</param>
/// <param name="ProviderName">随模板与 FRX 保存的标准提供程序名称。</param>
/// <param name="DefaultPort">该数据库的默认服务端口；文件型数据库为空。</param>
/// <param name="ConnectionStringExample">示例连接字符串占位提示。</param>
public sealed record DatabaseProviderDescriptor(
    DatabaseProviderKind Kind,
    string DisplayName,
    string ProviderName,
    int? DefaultPort,
    string ConnectionStringExample);

/// <summary>
/// 集中维护五大关系型数据库的提供程序名称解析、别名兼容与展示元数据。
/// </summary>
public static class DatabaseProviderCatalog
{
    /// <summary>获取所有内置支持的数据库描述列表。</summary>
    public static IReadOnlyList<DatabaseProviderDescriptor> All { get; } =
    [
        new(DatabaseProviderKind.SqlServer, "SQL Server", "MsSqlDataConnection", 1433, "Server=127.0.0.1,1433;Database=ReportDb;User Id=sa;Password=...;TrustServerCertificate=True;"),
        new(DatabaseProviderKind.MySql, "MySQL", "MySqlDataConnection", 3306, "Server=127.0.0.1;Port=3306;Database=report_db;User ID=root;Password=...;"),
        new(DatabaseProviderKind.PostgreSql, "PostgreSQL", "PostgresDataConnection", 5432, "Host=127.0.0.1;Port=5432;Database=report_db;Username=postgres;Password=...;"),
        new(DatabaseProviderKind.Sqlite, "SQLite", "SQLiteDataConnection", null, "Data Source=D:\\Data\\report.db;"),
        new(DatabaseProviderKind.Oracle, "Oracle", "OracleDataConnection", 1521, "Data Source=127.0.0.1:1521/ORCLPDB1;User Id=system;Password=...;"),
    ];

    /// <summary>根据数据库种类获取标准元数据描述。</summary>
    /// <param name="kind">数据库种类。</param>
    /// <returns>匹配的数据库描述。</returns>
    public static DatabaseProviderDescriptor GetDescriptor(DatabaseProviderKind kind) =>
        All.First(item => item.Kind == kind);

    /// <summary>将模板或 FRX 中的提供程序名称解析为内置数据库种类。</summary>
    /// <param name="provider">提供程序名称，例如 MsSqlDataConnection、MySQL、Npgsql 等。</param>
    /// <param name="kind">解析成功时返回对应数据库种类。</param>
    /// <returns>识别为内置五大数据库之一时返回真，否则返回假。</returns>
    public static bool TryParse(string? provider, out DatabaseProviderKind kind)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            kind = default;
            return false;
        }

        string normalized = provider.Trim().ToLowerInvariant();
        if (normalized is "mssql" or "sqlserver" or "sql server" or "mssqldataconnection" or "microsoft.data.sqlclient" or "system.data.sqlclient")
        {
            kind = DatabaseProviderKind.SqlServer;
            return true;
        }
        if (normalized is "mysql" or "mariadb" or "mysqldataconnection" or "mysqlconnector" or "mysql.data.mysqlclient")
        {
            kind = DatabaseProviderKind.MySql;
            return true;
        }
        if (normalized is "postgres" or "postgresql" or "pgsql" or "npgsql" or "postgresdataconnection" or "postgresqldataconnection")
        {
            kind = DatabaseProviderKind.PostgreSql;
            return true;
        }
        if (normalized is "sqlite" or "sqlite3" or "sqlitedataconnection" or "microsoft.data.sqlite" or "system.data.sqlite")
        {
            kind = DatabaseProviderKind.Sqlite;
            return true;
        }
        if (normalized is "oracle" or "oracledataconnection" or "oracle.manageddataaccess.client" or "oracle.manageddataaccess.core")
        {
            kind = DatabaseProviderKind.Oracle;
            return true;
        }

        kind = default;
        return false;
    }

    /// <summary>将数据库种类转换为标准模板 Provider 名称。</summary>
    /// <param name="kind">数据库种类。</param>
    /// <returns>标准提供程序名称。</returns>
    public static string ToProviderName(DatabaseProviderKind kind) => GetDescriptor(kind).ProviderName;
}
