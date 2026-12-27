namespace ArtsReport.Core;

/// <summary>标签中单个可编码存储区的数据来源和格式。未绑定且未配置文字代表不使用该区。</summary>
public sealed class RfidBank
{
    /// <summary>静态数据。绑定数据列或表达式时以实际求值结果为准。</summary>
    public string Data { get; set; } = string.Empty;

    /// <summary>当前行的数据列名，例如 Items.Epc，与表达式互斥。</summary>
    public string? DataColumn { get; set; }

    /// <summary>当前行的可选报表表达式，与数据列互斥。</summary>
    public string? Expression { get; set; }

    /// <summary>数据来源中的文字表示，最终统一转为十六进制字节。</summary>
    public RfidBankFormat DataFormat { get; set; }

    /// <summary>以 16 位字为单位的存储区偏移。</summary>
    public int Offset { get; set; }
}
