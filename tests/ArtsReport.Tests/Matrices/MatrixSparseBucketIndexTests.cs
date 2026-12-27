using System.Collections;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证稀疏索引的范围边界、稳定次序和真实字典查询次数。</summary>
public sealed class MatrixSparseBucketIndexTests
{
    /// <summary>10000列仅有三个真实桶，范围查询不逐格查字典，明细单格仍只查一次。</summary>
    [Fact]
    public void SparseRangesDoNotProbeAbsentCartesianCells()
    {
        CountingBuckets buckets = new(new() { [("R", "C8999")] = 9, [("R", "C123")] = 1, [("R", "C2000")] = 2 });
        var columns = Enumerable.Range(0, 10000).ToDictionary(index => $"C{index}", index => index, StringComparer.Ordinal);
        MatrixSparseBucketIndex<int> index = new(buckets, columns);
        Assert.Equal(new[] { 1, 2, 9 }, index.GetRange("R", 0, 10000));
        Assert.Equal(new[] { 2 }, index.GetRange("R", 124, 8875));
        Assert.Empty(index.GetRange("missing", 0, 10000));
        Assert.Equal(0, buckets.Lookups);
        Assert.Equal(new[] { 9, 1, 2 }, index.Values); // 总合计保留原字典插入顺序。
        Assert.Equal(new[] { 2 }, index.GetCell("R", "C2000"));
        Assert.Equal(1, buckets.Lookups);
    }

    /// <summary>半开区间边界与重复枚举不会错纳入末端或漏掉起点。</summary>
    [Theory]
    [InlineData(1, 1, "10")] [InlineData(2, 1, "")] [InlineData(3, 1, "30")]
    [InlineData(1, 2, "10")] [InlineData(1, 3, "10,30")] [InlineData(1, 0, "")]
    public void HalfOpenRangesKeepBoundariesAndCanBeReplayed(int start, int count, string expected)
    {
        MatrixSparseBucketIndex<int> index = new(new Dictionary<(string, string), int> { [("R", "C3")] = 30, [("R", "C1")] = 10 },
            new Dictionary<string, int> { ["C0"] = 0, ["C1"] = 1, ["C2"] = 2, ["C3"] = 3 });
        IEnumerable<int> range = index.GetRange("R", start, count);
        Assert.Equal(expected, string.Join(',', range));
        Assert.Equal(expected, string.Join(',', range));
    }

    /// <summary>行按调用方顺序，行内按最终列顺序；不能使用原桶插入顺序合并小计。</summary>
    [Fact]
    public void RowRangesPreserveRowMajorOrder()
    {
        MatrixSparseBucketIndex<int> index = new(new Dictionary<(string, string), int>
            { [("A", "Y")] = 2, [("B", "Y")] = 4, [("A", "X")] = 1, [("B", "X")] = 3 },
            new Dictionary<string, int> { ["X"] = 0, ["Y"] = 1 });
        Assert.Equal(new[] { 3, 4, 1, 2 }, index.GetRows(["B", "A"], 0, 2));
    }

    /// <summary>透明包装生产索引输入，统计查询数而非依赖不稳定耗时阈值。</summary>
    private sealed class CountingBuckets(Dictionary<(string Row, string Column), int> values) : IReadOnlyDictionary<(string Row, string Column), int>
    {
        public int Lookups { get; private set; }
        public int Count => values.Count;
        public IEnumerable<(string Row, string Column)> Keys => values.Keys;
        public IEnumerable<int> Values => values.Values;
        public int this[(string Row, string Column) key] => values[key];
        public bool ContainsKey((string Row, string Column) key) => values.ContainsKey(key);
        public bool TryGetValue((string Row, string Column) key, out int value) { Lookups++; return values.TryGetValue(key, out value); }
        public IEnumerator<KeyValuePair<(string Row, string Column), int>> GetEnumerator() => values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
