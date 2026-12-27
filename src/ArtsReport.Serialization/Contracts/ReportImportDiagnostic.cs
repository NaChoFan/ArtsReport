namespace ArtsReport.Serialization;

/// <summary>描述模板导入时已确认的兼容性损失，不包含原始 XML 或连接凭据。</summary>
/// <param name="Code">稳定诊断代码。</param>
/// <param name="Message">中文原因与处理说明。</param>
/// <param name="Path">原模板元素层级路径。</param>
/// <param name="Line">源文件行号；不可用时为零。</param>
/// <param name="Column">源文件列号；不可用时为零。</param>
public sealed record ReportImportDiagnostic(string Code, string Message, string Path, int Line, int Column);
