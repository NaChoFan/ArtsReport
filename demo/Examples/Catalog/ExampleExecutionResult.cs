using System.IO;

namespace Demo.Examples.Catalog;

/// <summary>
/// 表示一次示例调用的结构化执行结果，统一承载摘要、详细日志、二进制产物、落盘路径及 HTML 预览正文。
/// </summary>
public sealed class ExampleExecutionResult
{
    /// <summary>
    /// 获取本次执行的简短中文结论（例如“已生成 2 页 PDF，共 18,420 字节”）。
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// 获取详细的过程日志、文本内容或诊断报告，便于在界面结果区直接核对效果。
    /// </summary>
    public string DetailLog { get; init; } = string.Empty;

    /// <summary>
    /// 获取建议的输出文件名（含扩展名，例如 <c>sales.pdf</c>），无文件产物时为空。
    /// </summary>
    public string? OutputFileName { get; init; }

    /// <summary>
    /// 获取输出内容的 MIME 类型（例如 <c>application/pdf</c>、<c>text/html; charset=utf-8</c>）。
    /// </summary>
    public string ContentType { get; init; } = "text/plain; charset=utf-8";

    /// <summary>
    /// 获取生成的原始文件内容字节数组，可用于保存到磁盘或浏览器下载。
    /// </summary>
    public byte[]? OutputBytes { get; init; }

    /// <summary>
    /// 获取已经写入本地磁盘的绝对路径（例如模板保存、设计器保存或自动落盘的结果文件）。
    /// </summary>
    public string? SavedFilePath { get; init; }

    /// <summary>
    /// 获取可在浏览器中直接预览的 HTML 文本内容。
    /// </summary>
    public string? HtmlPreview { get; init; }

    /// <summary>
    /// 获取预览 HTML 是否需要启用交互工具栏沙箱（仅限服务端受控生成的交互查看器）。
    /// </summary>
    public bool IsInteractiveViewer { get; init; }

    /// <summary>
    /// 根据生成的字节内容快速构建带标准 MIME 类型的示例结果。
    /// </summary>
    /// <param name="summary">执行结果摘要。</param>
    /// <param name="fileName">输出文件名（用于推导 MIME 类型和下载名）。</param>
    /// <param name="bytes">生成的完整文件内容。</param>
    /// <param name="detailLog">可选补充说明日志。</param>
    /// <returns>包含字节内容及自动识别预览能力的 <see cref="ExampleExecutionResult"/>。</returns>
    public static ExampleExecutionResult FromFileBytes(
        string summary,
        string fileName,
        byte[] bytes,
        string? detailLog = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(bytes);

        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        string contentType = ResolveContentType(extension);
        string? htmlPreview = extension == ".html" ? System.Text.Encoding.UTF8.GetString(bytes) : null;
        string resolvedDetail = detailLog ?? (extension is ".txt" or ".csv" or ".json" or ".xml"
            ? System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')
            : $"输出文件：{fileName}\n文件大小：{bytes.Length:N0} 字节\nMIME 类型：{contentType}");

        return new ExampleExecutionResult
        {
            Summary = summary,
            DetailLog = resolvedDetail,
            OutputFileName = fileName,
            ContentType = contentType,
            OutputBytes = bytes,
            HtmlPreview = htmlPreview
        };
    }

    /// <summary>
    /// 根据扩展名推导常用输出格式的 MIME 类型。
    /// </summary>
    /// <param name="extension">带前导点的小写扩展名。</param>
    /// <returns>对应的标准 MIME 类型字符串。</returns>
    private static string ResolveContentType(string extension)
    {
        return extension switch
        {
            ".html" => "text/html; charset=utf-8",
            ".txt" => "text/plain; charset=utf-8",
            ".csv" => "text/csv; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".xml" => "application/xml; charset=utf-8",
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpeg" or ".jpg" => "image/jpeg",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".tiff" => "image/tiff",
            ".svg" => "image/svg+xml",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".ods" => "application/vnd.oasis.opendocument.spreadsheet",
            ".odt" => "application/vnd.oasis.opendocument.text",
            ".odp" => "application/vnd.oasis.opendocument.presentation",
            ".rtf" => "application/rtf",
            _ => "application/octet-stream"
        };
    }
}
