namespace Demo.Web.Models;

/// <summary>
/// 表示打开或保存 Web 在线设计器模板时的请求负载（不接受任意物理文件路径）。
/// </summary>
public sealed class SaveTemplateRequest
{
    /// <summary>
    /// 获取或设置服务端签发的 32 位模板编号；为空时自动创建新的模板副本。
    /// </summary>
    public string? TemplateId { get; set; }

    /// <summary>
    /// 获取或设置设计器导出的模板 JSON 正文；为空时以默认示例模板初始化。
    /// </summary>
    public string? Content { get; set; }
}
