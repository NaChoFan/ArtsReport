namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 提供设计器智能参考线的轴向吸附计算；算法不依赖浏览器坐标，便于画布和测试共同复用。
/// </summary>
public static class DesignerSnapEngine
{
    /// <summary>
    /// 在移动对象的多个锚点与候选参考轴之间寻找距离最近的匹配。
    /// </summary>
    /// <param name="movingAnchors">移动对象在同一坐标系中的边缘和中心锚点。</param>
    /// <param name="targetAxes">其他对象提供的候选边缘和中心轴。</param>
    /// <param name="tolerance">允许吸附的最大距离。</param>
    /// <param name="offset">命中时应施加到移动对象位置的修正量。</param>
    /// <param name="guide">命中的参考轴坐标。</param>
    /// <returns>找到容差内候选轴时返回 <see langword="true"/>。</returns>
    public static bool TryFindNearestOffset(
        IEnumerable<double> movingAnchors,
        IEnumerable<double> targetAxes,
        double tolerance,
        out double offset,
        out double guide)
    {
        ArgumentNullException.ThrowIfNull(movingAnchors);
        ArgumentNullException.ThrowIfNull(targetAxes);
        offset = 0;
        guide = 0;
        double nearestDistance = double.PositiveInfinity;
        foreach (double movingAnchor in movingAnchors)
        {
            foreach (double targetAxis in targetAxes)
            {
                double candidateOffset = targetAxis - movingAnchor;
                double distance = Math.Abs(candidateOffset);
                if (distance > tolerance || distance >= nearestDistance) continue;
                nearestDistance = distance;
                offset = candidateOffset;
                guide = targetAxis;
            }
        }
        return !double.IsPositiveInfinity(nearestDistance);
    }

    /// <summary>
    /// 在两个固定对象之间寻找可形成相等前后间距的移动位置。
    /// </summary>
    /// <param name="movingStart">移动对象当前轴向起点。</param>
    /// <param name="movingSize">移动对象轴向尺寸。</param>
    /// <param name="fixedBounds">其他对象的轴向起点和尺寸。</param>
    /// <param name="tolerance">允许吸附的最大位移。</param>
    /// <param name="result">命中时返回修正量、两侧边界和相等间距。</param>
    /// <returns>存在容差内等间距位置时返回 <see langword="true"/>。</returns>
    public static bool TryFindEqualGapOffset(
        double movingStart,
        double movingSize,
        IEnumerable<DesignerAxisBounds> fixedBounds,
        double tolerance,
        out DesignerEqualGapSnap result)
    {
        ArgumentNullException.ThrowIfNull(fixedBounds);
        DesignerAxisBounds[] ordered = fixedBounds.OrderBy(bounds => bounds.Start).ToArray();
        return TryFindOrderedEqualGapOffset(movingStart, movingSize, ordered, tolerance, out result);
    }

    /// <summary>复用本次拖动按起点稳定排序的边界，无需逐帧重排。</summary>
    /// <param name="movingStart">移动对象当前轴向起点。</param>
    /// <param name="movingSize">移动对象当前轴向尺寸。</param>
    /// <param name="ordered">按起点升序排列的静止对象边界。</param>
    /// <param name="tolerance">允许吸附的最大位移。</param>
    /// <param name="result">命中的等间距吸附结果。</param>
    /// <returns>存在容差内等间距位置时为真。</returns>
    internal static bool TryFindOrderedEqualGapOffset(double movingStart, double movingSize,
        DesignerAxisBounds[] ordered, double tolerance, out DesignerEqualGapSnap result)
    {
        DesignerAxisBounds moving = new(movingStart, movingSize);
        double nearestDistance = double.PositiveInfinity;
        result = default;
        for (int leftIndex = 0; leftIndex < ordered.Length - 1; leftIndex++)
        {
            // 前边界固定时，后边界越远，等间距位置越靠后。只需比较零偏移分界两侧的候选。
            double leadingEnd = ordered[leftIndex].End;
            ReadOnlySpan<DesignerAxisBounds> trailing = ordered.AsSpan(leftIndex + 1);
            int split = FindFirstOffset(trailing, leadingEnd, moving, 0);
            for (int index = Math.Max(0, split - 1); index <= split && index < trailing.Length; index++)
            {
                if (CalculateSnap(leadingEnd, trailing[index].Start, moving) is not { } snap) continue;
                double distance = Math.Abs(snap.Offset);
                if (distance > tolerance || distance >= nearestDistance) continue;

                // 不同起点经浮点舍入可能得到相同负偏移。保留按起点顺序首次命中的边界和间距。
                if (snap.Offset < 0 && index > 0)
                {
                    int first = FindFirstOffset(trailing[..index], leadingEnd, moving, snap.Offset);
                    if (first < index) snap = CalculateSnap(leadingEnd, trailing[first].Start, moving) ?? snap;
                }
                nearestDistance = distance;
                result = snap;
                if (distance == 0) return true;
            }
        }
        return !double.IsPositiveInfinity(nearestDistance);
    }

    /// <summary>按实际吸附偏移二分查找后边界。直接比较计算结果，避免反推起点引入额外舍入。</summary>
    /// <param name="trailing">按起点升序排列的后方对象。</param>
    /// <param name="leadingEnd">前方对象的终点，单位为毫米。</param>
    /// <param name="moving">移动对象在当前轴上的起点与尺寸，单位为毫米。</param>
    /// <param name="minimumOffset">可接受的最小有符号偏移，单位为毫米。</param>
    /// <returns>首个能容纳移动对象且达到指定偏移的下标，无匹配时返回候选数。</returns>
    private static int FindFirstOffset(ReadOnlySpan<DesignerAxisBounds> trailing, double leadingEnd,
        DesignerAxisBounds moving, double minimumOffset)
    {
        int low = 0, high = trailing.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (CalculateSnap(leadingEnd, trailing[middle].Start, moving)?.Offset >= minimumOffset)
                high = middle;
            else
                low = middle + 1;
        }
        return low;
    }

    /// <summary>在两个固定边界之间居中放置移动对象，保留原毫米坐标的运算顺序。</summary>
    /// <param name="leadingEnd">前方对象的终点。</param>
    /// <param name="trailingStart">后方对象的起点。</param>
    /// <param name="moving">移动对象在当前轴上的起点与尺寸。</param>
    /// <returns>等距放置所需的偏移与参考线信息，空间不足或坐标无效时为空。</returns>
    private static DesignerEqualGapSnap? CalculateSnap(double leadingEnd, double trailingStart, DesignerAxisBounds moving)
    {
        double available = trailingStart - leadingEnd - moving.Size;
        if (available < 0) return null;
        double gap = available / 2;
        double offset = leadingEnd + gap - moving.Start;
        return double.IsNaN(offset) ? null : new DesignerEqualGapSnap(offset, leadingEnd, trailingStart, gap);
    }
}
