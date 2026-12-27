namespace FastReport.Web.Services;

/// <summary>旧 MVC 控制器使用的预览输出服务。</summary>
public interface IReportService
{
    /// <summary>返回指定报表的 HTML 或适于嵌入的 HTML 正文。</summary>
    Task<string> GetReportAsync(WebReport report, GetReportServiceParams query, CancellationToken cancellationToken);
}
