namespace Demo.Web.Models;

/// <summary>
/// 表示服务端参数演示或打印确认的请求负载。
/// </summary>
public sealed class ParameterAndPrintRequest
{
    /// <summary>
    /// 获取或设置报表标题参数（对应模板 <c>Parameters.Caption</c>）。
    /// </summary>
    public string Caption { get; set; } = "由 Web 演示台传入的标题";

    /// <summary>
    /// 获取或设置用户是否已在浏览器页面明确确认向服务端默认打印机提交任务。
    /// </summary>
    public bool Confirmed { get; set; }
}
