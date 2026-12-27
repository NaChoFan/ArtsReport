namespace ArtsReport.Core;

/// <summary>标签存储区允许的源数据格式。</summary>
public enum RfidBankFormat
{
    /// <summary>每字节两位十六进制数字，不允许前缀、分隔符或空白。</summary>
    Hex,

    /// <summary>可打印 ASCII 文字，编码时转换为十六进制数据。</summary>
    Ascii,
}
