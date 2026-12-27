namespace ArtsReport.Desktop.Shared.Designer;

/// <summary>已经过来源、会话标识和消息格式校验的单次模板保存请求。</summary>
/// <param name="Id">用于匹配本次保存回执的请求标识。</param>
/// <param name="Content">当前文档导出的模板正文。</param>
/// <param name="Copy">是否另存为副本，不改变原文档的保存目标。</param>
internal sealed record DesignerSaveRequest(string Id, string Content, bool Copy);
