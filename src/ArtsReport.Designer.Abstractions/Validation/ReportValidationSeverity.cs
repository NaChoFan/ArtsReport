namespace ArtsReport.Designer.Abstractions;

/// <summary>指定模板校验问题的严重程度。</summary>
public enum ReportValidationSeverity
{
    /// <summary>提示信息，不阻止报表运行。</summary>
    Information,
    /// <summary>警告信息，报表可能仍可运行。</summary>
    Warning,
    /// <summary>错误信息，通常会造成布局或数据绑定失败。</summary>
    Error,
}
