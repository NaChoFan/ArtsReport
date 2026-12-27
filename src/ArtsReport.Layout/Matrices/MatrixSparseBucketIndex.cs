namespace ArtsReport.Layout;

/// <summary>按最终列轴顺序建立稀疏行邻接索引，范围聚合只枚举真实存在的桶。</summary>
internal sealed class MatrixSparseBucketIndex<T>
{
    private readonly IReadOnlyDictionary<(string Row, string Column), T> _buckets;
    private readonly Dictionary<string, IndexedBucket[]> _rows;

    /// <summary>在行列排序完成后构建一次；列序号须连续唯一，原桶字典在消费期间不可修改。</summary>
    public MatrixSparseBucketIndex(IReadOnlyDictionary<(string Row, string Column), T> buckets, IReadOnlyDictionary<string, int> columns, CancellationToken cancellationToken = default)
    {
        CancellationToken = cancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        _buckets = buckets;
        ColumnCount = columns.Count;
        _rows = buckets.GroupBy(pair => { cancellationToken.ThrowIfCancellationRequested(); return pair.Key.Row; }, StringComparer.Ordinal).ToDictionary(group => group.Key,
            group => group.Select(pair => { cancellationToken.ThrowIfCancellationRequested(); return new IndexedBucket(columns[pair.Key.Column], pair.Value); }).OrderBy(bucket => bucket.Column).ToArray(), StringComparer.Ordinal);
    }

    /// <summary>获取本次内部索引消费的取消令牌，用于外部表头/行物化边界。</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>获取明细列数，不含任何新增小计列。</summary>
    public int ColumnCount { get; }

    /// <summary>保持原字典插入顺序的全部桶；总合计仍沿用原合并顺序，避免浮点结果改变。</summary>
    public IEnumerable<T> Values
    {
        get
        {
            foreach (T value in _buckets.Values) { CancellationToken.ThrowIfCancellationRequested(); yield return value; }
            CancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>明细单格继续使用字典常数时间查找，不把稠密输出退化为范围搜索。</summary>
    public IEnumerable<T> GetCell(string row, string column)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (_buckets.TryGetValue((row, column), out T? value)) yield return value;
        CancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>列序号半开范围内二分定位起点，按最终列轴顺序枚举真实桶，空格不参与聚合。</summary>
    public IEnumerable<T> GetRange(string row, int start, int count)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (count <= 0 || !_rows.TryGetValue(row, out IndexedBucket[]? entries)) yield break;
        int low = 0, high = entries.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (entries[middle].Column < start) low = middle + 1; else high = middle;
        }
        long end = (long)start + count;
        for (int index = low; index < entries.Length && entries[index].Column < end; index++)
        { CancellationToken.ThrowIfCancellationRequested(); yield return entries[index].Value; }
        CancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>按调用方最终行轴顺序，再按最终列轴顺序枚举；不得按原字典顺序重排小计。</summary>
    public IEnumerable<T> GetRows(IEnumerable<string> rows, int start, int count)
    {
        CancellationToken.ThrowIfCancellationRequested();
        foreach (string row in rows)
        {
            CancellationToken.ThrowIfCancellationRequested();
            foreach (T value in GetRange(row, start, count)) yield return value;
        }
        CancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>索引只保存桶引用与最终列序号，不复制聚合值或增加不存在的格。</summary>
    private readonly record struct IndexedBucket(int Column, T Value);
}
