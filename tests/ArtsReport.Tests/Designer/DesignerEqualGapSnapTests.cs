using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>核对等间距吸附的位移、两条参考线和间距，避免优化后拖动落点或提示跳变。</summary>
public sealed class DesignerEqualGapSnapTests
{
    /// <summary>容差边界内正负偏移等距、前方对象同起点或负偏移舍入相同时，保留稳定排序后的首对边界。</summary>
    [Fact]
    public void TiesKeepFirstPairInStableStartOrder()
    {
        Assert.True(DesignerSnapEngine.TryFindEqualGapOffset(15, 10,
            [new(32, 10), new(0, 10), new(28, 10)], 1, out var oppositeOffsets));
        Assert.Equal(new DesignerEqualGapSnap(-1, 10, 28, 4), oppositeOffsets);

        Assert.True(DesignerSnapEngine.TryFindEqualGapOffset(14, 10,
            [new(0, 10), new(0, 6), new(30, 10)], 1, out var sameStart));
        Assert.Equal(new DesignerEqualGapSnap(1, 10, 30, 5), sameStart);

        Assert.True(DesignerSnapEngine.TryFindEqualGapOffset(100, 10,
            [new(Math.BitIncrement(30), 10), new(0, 10), new(30, 10)], 85, out var roundedOffsets));
        Assert.Equal(new DesignerEqualGapSnap(-85, 10, 30, 5), roundedOffsets);
    }

    /// <summary>用固定种子的混合坐标覆盖无候选、重叠、重复起点、零尺寸、刚好容纳和小数舍入等情况。</summary>
    [Fact]
    public void BinarySearchMatchesEveryPairScan()
    {
        Random random = new(20261226);
        for (int sample = 0; sample < 500; sample++)
        {
            double scale = sample % 2 == 0 ? 1 : 3.78;
            DesignerAxisBounds[] bounds = Enumerable.Range(0, sample % 65)
                .Select(_ => new DesignerAxisBounds(random.Next(-10, 60) / scale, random.Next(0, 24) / scale))
                .ToArray();
            DesignerAxisBounds moving = new(random.Next(-30, 90) / scale, random.Next(0, 32) / scale);
            double tolerance = sample % 3 == 0 ? 0 : sample % 3 == 1 ? 1.5 : 100;
            DesignerEqualGapSnap? expected = ScanEveryPair(bounds, moving, tolerance);

            bool found = DesignerSnapEngine.TryFindEqualGapOffset(moving.Start, moving.Size, bounds, tolerance, out var actual);
            Assert.Equal(expected.HasValue, found);
            Assert.Equal(expected.GetValueOrDefault(), actual);
        }
    }

    /// <summary>按旧版双重循环穷举候选，作为独立参照，不调用生产二分或偏移计算方法。</summary>
    /// <param name="bounds">未排序的固定对象轴向范围，单位为毫米。</param>
    /// <param name="moving">移动对象在当前轴上的起点和尺寸，单位为毫米。</param>
    /// <param name="tolerance">允许吸附的最大位移，单位为毫米。</param>
    /// <returns>最近且最先命中的边界对，无合法位置时为空。</returns>
    private static DesignerEqualGapSnap? ScanEveryPair(DesignerAxisBounds[] bounds, DesignerAxisBounds moving, double tolerance)
    {
        var ordered = bounds.OrderBy(item => item.Start).ToArray();
        DesignerEqualGapSnap? best = null;
        for (int left = 0; left < ordered.Length - 1; left++)
        {
            for (int right = left + 1; right < ordered.Length; right++)
            {
                double available = ordered[right].Start - ordered[left].End - moving.Size;
                if (available < 0) continue;
                double gap = available / 2;
                double offset = ordered[left].End + gap - moving.Start;
                if (Math.Abs(offset) > tolerance || best is { } prior && Math.Abs(offset) >= Math.Abs(prior.Offset)) continue;
                best = new DesignerEqualGapSnap(offset, ordered[left].End, ordered[right].Start, gap);
            }
        }
        return best;
    }
}
