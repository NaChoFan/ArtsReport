namespace ArtsReport.Export.Pdf;

/// <summary>可由 PDF 阅读器直接修改的交互域类型。</summary>
public enum PdfFormFieldKind
{
    /// <summary>单行文本框。</summary>
    Text,

    /// <summary>可独立选择或取消选择的复选框。</summary>
    CheckBox,

    /// <summary>供支持数字签名的 PDF 阅读器签署的空白签名域，不包含签名值或证书。</summary>
    Signature,
}
