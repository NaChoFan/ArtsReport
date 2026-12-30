using ArtsReport.AspNetCore.Designer;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>向 ASP.NET Core 宿主注册报表设计器所需的请求上下文和独立会话缓存。</summary>
public static class ArtsReportServiceCollectionExtensions
{
    /// <summary>注册当前应用共享的设计会话。请在构建应用前调用，并通过 MapArtsReport 挂载设计器。</summary>
    /// <param name="services">宿主使用的依赖注入服务集合。</param>
    /// <returns>原服务集合，可继续注册其他业务服务。</returns>
    /// <exception cref="ArgumentNullException">服务集合为空。</exception>
    public static IServiceCollection AddArtsReport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpContextAccessor();
        services.TryAddSingleton<DesignerSessions>();
        return services;
    }
}
