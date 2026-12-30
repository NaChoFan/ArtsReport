namespace ArtsReport.Core;

/// <summary>指定固定页眉、页脚及其子带在何种逻辑页码下可见。</summary>
public enum ReportPageParity
{
    /// <summary>奇偶页均可见。</summary>
    All,

    /// <summary>仅奇数页可见。</summary>
    Odd,

    /// <summary>仅偶数页可见。</summary>
    Even,
}
