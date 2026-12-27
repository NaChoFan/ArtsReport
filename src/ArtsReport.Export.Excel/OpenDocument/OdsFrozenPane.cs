namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>本次导出已验证并捕获的工作表冻结计数，和调用方可变映射脱离。</summary>
/// <param name="Rows">顶部冻结行数。</param>
/// <param name="Columns">左侧冻结列数。</param>
internal readonly record struct OdsFrozenPane(int Rows, int Columns)
{
    /// <summary>至少一轴明确冻结时才需要持久化应用视图设置。</summary>
    internal bool IsFrozen => Rows != 0 || Columns != 0;
}
