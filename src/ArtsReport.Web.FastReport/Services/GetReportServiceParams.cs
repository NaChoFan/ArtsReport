using Microsoft.AspNetCore.Http;

namespace FastReport.Web.Services;

/// <summary>旧预览接口的请求选项。</summary>
public sealed class GetReportServiceParams
{
    /// <summary>yes 表示将预览嵌入现有页面。</summary>
    public string? RenderBody { get; set; }
    /// <summary>只接受与呈现相关的查询参数，不接受模板路径或脚本。</summary>
    public static GetReportServiceParams ParseRequest(HttpRequest request) => new() { RenderBody = request.Query["renderBody"] };
}
