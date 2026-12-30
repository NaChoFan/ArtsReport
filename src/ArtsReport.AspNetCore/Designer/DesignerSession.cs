using Microsoft.AspNetCore.Http;

namespace ArtsReport.AspNetCore.Designer;

/// <summary>单个设计窗口持有的数据快照和保存回调，不保留发起请求的上下文。</summary>
internal sealed class DesignerSession
{
    /// <summary>已认证用户的标识。匿名请求仅凭随机会话令牌访问。</summary>
    internal required string? Owner { get; init; }

    /// <summary>浏览器显示和下载时使用的文件基础名，不能用作服务器保存路径。</summary>
    internal required string FileName { get; init; }

    /// <summary>打开时或最近一次保存成功后的模板 JSON。</summary>
    internal required string Content { get; set; }

    /// <summary>只用于预览的独立样本 JSON。未提供样本时为空。</summary>
    internal required string? Preview { get; init; }

    /// <summary>使用保存请求上下文提交模板的回调。为空时由浏览器下载。</summary>
    internal required Func<HttpContext, string, CancellationToken, Task>? Save { get; init; }

    /// <summary>串行化本窗口的保存操作，避免同一窗口并发写入。</summary>
    internal SemaphoreSlim SaveLock { get; } = new(1, 1);
}
