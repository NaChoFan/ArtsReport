using ArtsReport.Data.Database;

namespace ArtsReport.Data.Providers;

/// <summary>
/// 批量注册五种数据库方言。连接由宿主通过 <see cref="System.Data.Common.DbProviderFactories"/> 提供。
/// 仅用单一数据库时，可将带有连接回调的方言工厂直接注册到报表实例。
/// </summary>
public static class BuiltInDatabaseProviders
{
    /// <summary>创建包含五种方言的注册表，调用时不加载任何驱动。</summary>
    /// <returns>独立的方言注册表。</returns>
    public static DatabaseProviderRegistry CreateDefaultRegistry() => RegisterAll(new DatabaseProviderRegistry());

    /// <summary>向指定注册表添加或替换五种方言工厂。</summary>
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
