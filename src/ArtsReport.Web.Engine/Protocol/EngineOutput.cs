namespace ArtsReport.Web.Protocol;

/// <summary>一次准备产生的设计快照、预览或打印结果。</summary>
internal sealed class EngineOutput
{
    /// <summary>导入失败时的中文诊断，成功时为空。</summary>
    public string? Error { get; set; }
    /// <summary>预览 HTML、设计模型或经校验的 FRX 正文。</summary>
    public string Content { get; set; } = "";
    /// <summary>仅供当前设计会话使用的版本一数据包。</summary>
    public string? PreviewData { get; set; }
    /// <summary>按物理页顺序输出的 PNG。</summary>
    public byte[][] Pages { get; set; } = Array.Empty<byte[]>();
    /// <summary>多页打印流的连续纸张图片，单页复用第一张。</summary>
    public byte[]? Continuous { get; set; }
}
