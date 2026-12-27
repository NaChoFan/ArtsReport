using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>一遍分页内共享的断打进度。仅根记录消耗已印数量，关联明细、子报表和下一遍分页不共享它。</summary>
internal sealed class ContinuationCursor(PrintContinuation request)
{
    private int _remaining = request.SkipRows;

    /// <summary>获取首张纸的绝对起印坐标。</summary>
    public double StartMillimeters { get; } = request.GetStartMillimeters();

    /// <summary>消耗当前主数据带中已印的记录并返回本带跳过数。</summary>
    public int Consume(int available)
    {
        int skip = Math.Min(_remaining, available);
        _remaining -= skip;
        return skip;
    }
}
