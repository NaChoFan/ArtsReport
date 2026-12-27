using FastReport.Web.Services;
using ArtsReport.Web.Designer;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>为原先使用 AddFastReport 的业务宿主注册 ArtsReport。</summary>
public static class RegistrationExtensions
{
    /// <summary>仅注册设计会话及预览、图片导出服务，不启动站点。</summary>
    public static IServiceCollection AddFastReport(this IServiceCollection services) => Register(services, null);

    /// <summary>将设计器页面、资源与会话一起挂载到业务网关下，使用浏览器当前站点。</summary>
    /// <param name="services">业务宿主的服务集合。</param>
    /// <param name="designerPath">以斜杠开头的应用内路径，不含 PathBase 和末尾斜杠。</param>
    public static IServiceCollection AddFastReport(this IServiceCollection services, string designerPath)
    {
        if (string.IsNullOrEmpty(designerPath) || !designerPath.StartsWith('/') ||
            designerPath.Split('/').Skip(1).Any(segment => segment is "" or "." or ".." ||
                segment.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '-' or '.'))))
            throw new ArgumentException("设计器挂载路径必须为应用内路径，例如 /report/_artsreport。", nameof(designerPath));
        return Register(services, designerPath);
    }

    private static IServiceCollection Register(IServiceCollection services, string? designerPath)
    {
        services.AddHttpContextAccessor();
        services.TryAddSingleton(_ => new DesignSessions(designerPath));
        services.TryAddSingleton<IReportService, ReportService>();
        services.TryAddSingleton<IPrintService, ReportService>();
        return services;
    }
}
