namespace ArtsReport.Core;

/// <summary>
/// 指定 DataBand 多栏记录的填充顺序。
/// </summary>
public enum DataBandColumnLayout
{
    /// <summary>先从左到右填满一行，再向下换行。</summary>
    AcrossThenDown,

    /// <summary>先从上到下填满一列，再向右换列。</summary>
    DownThenAcross,
}
