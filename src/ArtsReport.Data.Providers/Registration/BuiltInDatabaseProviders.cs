using ArtsReport.Data.Database;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 提供内置五大关系型数据库提供程序的统一注册入口（SQL Server、MySQL、PostgreSQL、SQLite、Oracle）。
/// </summary>
public static class BuiltInDatabaseProviders
{
    /// <summary>创建已注册全部五大内置数据库提供程序的默认注册表。</summary>
    /// <returns>包含全部内置驱动的注册表。</returns>
    public static DatabaseProviderRegistry CreateDefaultRegistry() => RegisterAll(new DatabaseProviderRegistry());

    /// <summary>向指定注册表批量注册全部五大内置数据库提供程序。</summary>
    /// <param name="registry">目标提供程序注册表。</param>
    /// <returns>同一注册表实例，便于链式调用。</returns>
    public static DatabaseProviderRegistry RegisterAll(DatabaseProviderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry
            .Register(new SqlServerProviderFactory())
            .Register(new MySqlProviderFactory())
            .Register(new PostgreSqlProviderFactory())
            .Register(new SqliteProviderFactory())
            .Register(new OracleProviderFactory());
    }
}
