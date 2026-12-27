namespace Demo.Web.Models;

/// <summary>
/// 表示在线运行示例后返回给浏览器的结构化结果。
/// </summary>
public sealed class ExampleRunResponseDto
{
    /// <summary>
    /// 获取本次执行的简短中文结论。
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// 获取详细的执行日志或文本结果。
    /// </summary>
    public required string DetailLog { get; init; }

    /// <summary>
    /// 获取服务端执行耗时（毫秒）。
    /// </summary>
    public long ElapsedMilliseconds { get; init; }

    /// <summary>
    /// 获取建议下载或展示的文件名。
    /// </summary>
    public string? OutputFileName { get; init; }

    /// <summary>
    /// 获取输出内容的 MIME 类型。
    /// </summary>
    public required string ContentType { get; init; }

    /// <summary>
    /// 获取可直接放入沙箱预览的 HTML 正文。
    /// </summary>
    public string? HtmlPreview { get; init; }

    /// <summary>
    /// 获取 HTML 预览是否需要启用交互工具栏脚本（仅限服务端生成的受控交互查看器）。
    /// </summary>
    public bool IsInteractiveViewer { get; init; }

    /// <summary>
    /// 获取用于浏览器图片直显或一键下载的 Base64 文件内容。
    /// </summary>
    public string? Base64Content { get; init; }

    /// <summary>
    /// 获取服务端已落盘的文件路径（用于保存模板等场景展示）。
    /// </summary>
    public string? SavedFilePath { get; init; }
}
