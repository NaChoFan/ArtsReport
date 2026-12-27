namespace Demo.Web.Models;

/// <summary>
/// 表示前端调用示例执行接口时传入的在线参数集合。
/// </summary>
public sealed class WebExampleRunRequest
{
    /// <summary>
    /// 获取或设置参数键值对（键为 C# 参数名，值为用户填写的字符串文本）。
    /// </summary>
    public Dictionary<string, string>? Parameters { get; set; }
}
