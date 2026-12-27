namespace Demo.WebSupport.Models;

/// <summary>原生宿主与现有设计器之间传递的模板快照。</summary>
public sealed class DemoTemplate
{
    /// <summary>模板内容。</summary>
    public string Content { get; set; } = "";
    /// <summary>格式文件名。</summary>
    public string FileName { get; set; } = "report.artsreport.json";
    /// <summary>服务端确认写入的模板路径；提交时由服务端确定，不采用网页提供的值。</summary>
    public string? SavedPath { get; set; }
}
