namespace ArtsReport.Designer.Abstractions;

/// <summary>描述模板校验发现的一个可定位问题。</summary>
public sealed record ReportValidationIssue
{
    /// <summary>获取问题严重程度。</summary>
    public required ReportValidationSeverity Severity { get; init; }
    /// <summary>获取稳定的问题代码，便于界面筛选和自动化处理。</summary>
    public required string Code { get; init; }
    /// <summary>获取中文问题说明。</summary>
    public required string Message { get; init; }
    /// <summary>获取页面、Band 或组件的定位路径。</summary>
    public required string Path { get; init; }
    /// <summary>获取可直接定位的页面、Band 或组件标识；无法定位到具体对象时为空。</summary>
    public string? ObjectId { get; init; }
}
