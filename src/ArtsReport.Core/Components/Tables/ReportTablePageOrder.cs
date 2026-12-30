namespace ArtsReport.Core;

/// <summary>宽表二维分页顺序。折行模式仅用于按列构建的动态表格。</summary>
public enum ReportTablePageOrder
{
    /// <summary>先把同一纵向分段向右输出，再进入下一纵向分段。</summary>
    AcrossThenDown,
    /// <summary>先把当前横向面板向下输出完，再进入右侧面板。</summary>
    DownThenAcross,
    /// <summary>按列构建的动态表格切为面板，在本页余量足够时继续向下排印。</summary>
    Wrapped,
}
