using ArtsReport.Layout;

namespace ArtsReport.Export.Pdf;

/// <summary>由授权宿主指定的单个 PDF 表单域，位置基于已经分页的物理纸张。</summary>
public sealed class PdfFormField
{
    /// <summary>当前文档唯一的字段名。单层字段名不能含句点或控制字符。</summary>
    public required string Name { get; init; }

    /// <summary>从一开始的物理页码，默认第一页。</summary>
    public int PageNumber { get; init; } = 1;

    /// <summary>从物理页左上角起算的毫米矩形，必须完全位于页面内。</summary>
    public required LayoutRectangle Bounds { get; init; }

    /// <summary>字段类型，默认单行文本框。</summary>
    public PdfFormFieldKind Kind { get; init; }

    /// <summary>文本框初始内容，同步写入表单重置时使用的默认值。</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>复选框的初始和重置状态。</summary>
    public bool Checked { get; init; }

    /// <summary>文本字号，单位为磅，支持 1 到 144 磅。</summary>
    public double FontSize { get; init; } = 10;
}
