namespace FastReport.Web.Services;

/// <summary>提供旧控制器注入的打印能力，通过准备页生成连续 PNG，不操作服务器打印机。</summary>
public interface IPrintService
{
    /// <summary>返回已准备页面的连续纸 PNG 副本。</summary>
    byte[] ExportPng(WebReport report);
}
