namespace ArtsReport.Rendering.Navigation;

/// <summary>为 HTML、SVG 和 PDF 统一解析已求值的外部链接，避免各格式的协议白名单漂移。</summary>
internal static class ReportLinkTarget
{
    /// <summary>规范化网络或邮件链接。过滤控制字符及非绝对地址，拒绝文件、脚本和自定义协议。</summary>
    /// <param name="value">模板表达式的结果，允许为空或带首尾空白。</param>
    /// <returns>可写入目标格式的绝对 URI，无法安全识别时返回空引用。调用方仍须按输出语法转义。</returns>
    internal static string? ResolveUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) ||
            !Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri)) return null;

        return uri.Scheme is "http" or "https" or "mailto" ? uri.AbsoluteUri : null;
    }
}
