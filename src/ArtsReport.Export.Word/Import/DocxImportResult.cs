using ArtsReport.Core;

namespace ArtsReport.Export.Word.Import;

/// <summary>包含独立可编辑的报表模型，以及从 Word 转换时发生的近似处理和忽略项。</summary>
public sealed class DocxImportResult
{
    /// <summary>组合本次导入的模型和去重后的诊断。</summary>
    /// <param name="document">没有脚本、数据源或可执行表达式的静态模型。</param>
    /// <param name="diagnostics">导入器实际遇到的损失。</param>
    internal DocxImportResult(ReportDocument document, IEnumerable<string> diagnostics)
    {
        Document = document;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
    }

    /// <summary>可直接交给设计器或布局引擎的报表。</summary>
    public ReportDocument Document { get; }

    /// <summary>按首次发现顺序列出的转换提示，不包含文档正文或外部目标地址。</summary>
    public IReadOnlyList<string> Diagnostics { get; }
}
