using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>保存 AcrossThenDown 主从列块在当前横向行中的共同起点和最大底部。</summary>
internal sealed class AcrossThenDownLayoutState
{
    /// <summary>获取当前列块序列所属的顶级 DataBand。</summary>
    public ReportBand? OwnerBand { get; private set; }

    /// <summary>获取当前横向行的共同起始纵坐标。</summary>
    public double StartY { get; private set; }

    /// <summary>获取当前横向行中所有列块的最大底部。</summary>
    public double MaximumBottom { get; private set; }

    /// <summary>获取当前列块实际使用的零基栏位；预分页后可能与静态计划栏位不同。</summary>
    public int ColumnIndex { get; private set; }

    /// <summary>获取当前栏已经输出的 Band 分段数，用于判断超高原子行能否留在空栏。</summary>
    public int BandsInColumn { get; private set; }

    /// <summary>判断状态是否属于指定顶级 DataBand。</summary>
    public bool IsFor(ReportBand band) => ReferenceEquals(OwnerBand, band);

    /// <summary>开始新的一行横向列块。</summary>
    public void BeginRow(ReportBand ownerBand, double startY, int columnIndex = 0)
    {
        OwnerBand = ownerBand;
        StartY = startY;
        MaximumBottom = startY;
        ColumnIndex = columnIndex;
        BandsInColumn = 0;
    }

    /// <summary>在当前横向行切换到指定栏位。</summary>
    public void MoveToColumn(int columnIndex)
    {
        ColumnIndex = Math.Max(0, columnIndex);
        BandsInColumn = 0;
    }

    /// <summary>记录当前列块内一个 Band 的底部。</summary>
    public void AddBand(double bottom)
    {
        BandsInColumn++;
        MaximumBottom = Math.Max(MaximumBottom, bottom);
    }

    /// <summary>清除当前横向行状态。</summary>
    public void Reset()
    {
        OwnerBand = null;
        StartY = 0;
        MaximumBottom = 0;
        ColumnIndex = 0;
        BandsInColumn = 0;
    }
}
