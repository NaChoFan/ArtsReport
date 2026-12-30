using System.Data.Common;

namespace ArtsReport.Data.Providers;

/// <summary>仅从宿主的 ADO.NET 注册表获取连接工厂，不根据模板查找或加载驱动程序集。</summary>
internal static class RegisteredConnection
{
    /// <summary>用方言对应的固定名称查找宿主注册的驱动。连接字符串无效时及时释放新建的连接。</summary>
    /// <param name="provider">方言适配器指定的 ADO.NET 提供程序名称。</param>
    /// <param name="connectionString">宿主允许使用的连接字符串。</param>
    /// <returns>由调用方负责打开和释放的新连接。</returns>
    /// <exception cref="ReportDataSourceException">宿主未注册工厂或工厂未提供连接。</exception>
    internal static DbConnection Create(string provider, string connectionString)
    {
        if (!DbProviderFactories.TryGetFactory(provider, out DbProviderFactory? factory))
            throw new ReportDataSourceException($"宿主未注册 {provider}，请提供连接创建回调或注册 ADO.NET 工厂。");

        DbConnection connection = factory.CreateConnection()
            ?? throw new ReportDataSourceException($"{provider} 工厂没有创建数据库连接。");
        try
        {
            connection.ConnectionString = connectionString;
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
