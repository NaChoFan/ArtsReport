namespace ArtsReport.Core;

/// <summary>宽表二维分页顺序；Wrapped仅保留原生声明，当前运行层明确拒绝，不能用其他顺序冒充。</summary>
public enum ReportTablePageOrder
{
    /// <summary>先把同一纵向分段向右输出，再进入下一纵向分段。</summary>
    AcrossThenDown,
    /// <summary>先把当前横向面板向下输出完，再进入右侧面板。</summary>
    DownThenAcross,
    /// <summary>原生同页绕排模式；当前尚未实现。</summary>
    Wrapped,
}
