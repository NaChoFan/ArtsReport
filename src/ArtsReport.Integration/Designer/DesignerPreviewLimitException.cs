namespace ArtsReport.Integration.Designer;

/// <summary>仅标识本次自动快照超限。普通数据错误和显式样本验证不得触发无数据设计。</summary>
/// <param name="message">包含具体容量上限的提示，禁止包含业务记录。</param>
internal sealed class DesignerPreviewLimitException(string message) : Exception(message)
{
}
