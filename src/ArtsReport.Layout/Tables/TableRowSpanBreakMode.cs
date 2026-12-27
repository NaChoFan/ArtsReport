namespace ArtsReport.Layout;

/// <summary>统一原子行块入口的跨度策略；KeepRows始终原子，只有所选类别的RowSpan允许切开。</summary>
internal enum TableRowSpanBreakMode
{
    Atomic,
    MatrixParents,
    All,
}
