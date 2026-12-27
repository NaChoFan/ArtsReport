namespace FastReport.Web;

/// <summary>Web 报表呈现方式。</summary>
public enum WebReportMode
{
    /// <summary>呈现已准备的网页。</summary>
    Preview,
    /// <summary>创建独立的 WASM 设计会话。</summary>
    Designer
}
