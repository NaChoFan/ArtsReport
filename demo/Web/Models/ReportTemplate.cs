namespace Demo.Web.Models;

/// <summary>浏览器只传模板正文和文件名，不能指定服务器上的文件路径。</summary>
/// <param name="FileName">所选文件的名称，含模板格式后缀。</param>
/// <param name="Content">模板原文或设计器导出的草稿。</param>
internal sealed record ReportTemplate(string FileName, string Content);
