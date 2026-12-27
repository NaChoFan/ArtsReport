using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 保存 DownThenAcross 连续记录流在当前页面和栏位中的分页状态。
/// </summary>
internal sealed class DownThenAcrossLayoutState
{
    /// <summary>获取当前分栏所属的 DataBand。</summary>
    public ReportBand? Band { get; private set; }

    /// <summary>获取当前零基栏位。</summary>
    public int ColumnIndex { get; private set; }

    /// <summary>获取当前页面所有已用栏位中的最大底部坐标。</summary>
    public double MaximumBottom { get; private set; }

    /// <summary>获取当前栏已经输出的记录数。</summary>
    public int RowsInColumn { get; private set; }

    /// <summary>获取本页各栏共同使用的起始纵坐标。</summary>
    public double StartY { get; private set; }

    /// <summary>判断当前状态是否属于指定 DataBand。</summary>
    public bool IsFor(ReportBand band) => ReferenceEquals(Band, band);

    /// <summary>从当前页面的指定纵坐标开始一段新的分栏记录流。</summary>
    public void Begin(ReportBand band, double startY)
    {
        Band = band;
        ColumnIndex = 0;
        StartY = startY;
        MaximumBottom = startY;
        RowsInColumn = 0;
    }

    /// <summary>在同一页面切换到下一栏，并从共同起始纵坐标重新向下布局。</summary>
    public void MoveToNextColumn()
    {
        ColumnIndex++;
        RowsInColumn = 0;
    }

    /// <summary>全部栏位已满后，在新页第一栏重新开始。</summary>
    public void BeginNewPage(double startY)
    {
        ColumnIndex = 0;
        StartY = startY;
        MaximumBottom = startY;
        RowsInColumn = 0;
    }

    /// <summary>记录一个已输出 Band 的底部，用于最后恢复后续 Band 的纵向游标。</summary>
    public void AddRow(double bottom)
    {
        RowsInColumn++;
        MaximumBottom = Math.Max(MaximumBottom, bottom);
    }

    /// <summary>清除活动记录流。</summary>
    public void Reset()
    {
        Band = null;
        ColumnIndex = 0;
        StartY = 0;
        MaximumBottom = 0;
        RowsInColumn = 0;
    }
}
