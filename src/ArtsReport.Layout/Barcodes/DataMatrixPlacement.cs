namespace ArtsReport.Layout.Barcodes;

/// <summary>在去掉定位边框的数据区布置 ECC 200 码字，再逐区插入时钟轨和实线边框。</summary>
internal sealed class DataMatrixPlacement
{
    private readonly int _rows;
    private readonly int _columns;
    private readonly bool?[,] _bits;

    /// <summary>为一个符号建立独立的占用图，空值表示当前位置尚未写入码字。</summary>
    /// <param name="rows">移除所有定位边框后的数据区行数。</param>
    /// <param name="columns">移除所有定位边框后的数据区列数。</param>
    internal DataMatrixPlacement(int rows, int columns)
    {
        _rows = rows;
        _columns = columns;
        _bits = new bool?[rows, columns];
    }

    /// <summary>对角线折返扫描，按 ECC 200 角部规则与常规八位图案放置全部码字。</summary>
    /// <param name="words">含填充和纠错的完整字节序列。</param>
    /// <param name="regions">从左到右的数据区域数量。传统矩形码仅有一行区域。</param>
    /// <returns>含定位边框的行优先黑白模块。</returns>
    /// <exception cref="InvalidOperationException">码字数与矩阵不匹配时拒绝交付。</exception>
    internal List<bool> Draw(byte[] words, int regions)
    {
        int row = 4, col = 0, index = 0;
        int n = _rows, m = _columns;
        do
        {
            // 矩形的数据区列数与行数余数可能不同，需要另外两种角部排列。
            if (row == n && col == 0)
                Place(words[index++], [(n-1,0),(n-1,1),(n-1,2),(0,m-2),(0,m-1),(1,m-1),(2,m-1),(3,m-1)]);
            if (row == n - 2 && col == 0 && m % 4 != 0)
                Place(words[index++], [(n-3,0),(n-2,0),(n-1,0),(0,m-4),(0,m-3),(0,m-2),(0,m-1),(1,m-1)]);
            if (row == n - 2 && col == 0 && m % 8 == 4)
                Place(words[index++], [(n-3,0),(n-2,0),(n-1,0),(0,m-2),(0,m-1),(1,m-1),(2,m-1),(3,m-1)]);
            if (row == n + 4 && col == 2 && m % 8 == 0)
                Place(words[index++], [(n-1,0),(n-1,m-1),(0,m-3),(0,m-2),(0,m-1),(1,m-3),(1,m-2),(1,m-1)]);

            do
            {
                if (row < n && col >= 0 && _bits[row, col] is null) PlaceUtah(row, col, words[index++]);
                row -= 2;
                col += 2;
            } while (row >= 0 && col < m);
            row++;
            col += 3;

            do
            {
                if (row >= 0 && col < m && _bits[row, col] is null) PlaceUtah(row, col, words[index++]);
                row += 2;
                col -= 2;
            } while (row < n && col >= 0);
            row += 3;
            col++;
        } while (row < n || col < m);

        if (index != words.Length) throw new InvalidOperationException("Data Matrix 码字数量与矩阵尺寸不匹配。");
        if (_bits[n - 1, m - 1] is null)
        {
            _bits[n - 1, m - 1] = true;
            _bits[n - 2, m - 2] = true;
        }
        return AddBorders(regions);
    }

    /// <summary>按常规八模块图案从最高位到最低位依次布置。</summary>
    /// <param name="r">图案右下角所在行。</param>
    /// <param name="c">图案右下角所在列。</param>
    /// <param name="word">一个完整码字。</param>
    private void PlaceUtah(int r, int c, byte word) =>
        Place(word, [(r-2,c-2),(r-2,c-1),(r-1,c-2),(r-1,c-1),(r-1,c),(r,c-2),(r,c-1),(r,c)]);

    /// <summary>模组超出上边或左边时，按数据区尺寸修正另一轴坐标后回绕到对边。</summary>
    /// <param name="word">待放置的字节。</param>
    /// <param name="points">八个模块的逻辑行列坐标。</param>
    private void Place(byte word, ReadOnlySpan<(int Row, int Col)> points)
    {
        for (int i = 0; i < 8; i++)
        {
            var (row, col) = points[i];
            if (row < 0) { row += _rows; col += 4 - ((_rows + 4) % 8); }
            if (col < 0) { col += _columns; row += 4 - ((_columns + 4) % 8); }
            _bits[row, col] = (word & (128 >> i)) != 0;
        }
    }

    /// <summary>为每个区域添加左、下实线和上、右交替线，按渲染器行优先顺序输出。</summary>
    /// <param name="regions">从左到右的数据区域数量。传统矩形码仅有一行区域。</param>
    /// <returns>含内部区域分隔边框的深浅模块数组。</returns>
    private List<bool> AddBorders(int regions)
    {
        int vertical = _rows == _columns ? regions : 1;
        int innerWidth = _columns / regions, innerHeight = _rows / vertical;
        int outer = _columns + (2 * regions);
        List<bool> result = new(outer * (_rows + 2 * vertical));
        for (int row = 0; row < _rows; row++)
        {
            if (row % innerHeight == 0)
                for (int col = 0; col < outer; col++) result.Add(col % 2 == 0);
            for (int col = 0; col < _columns; col++)
            {
                if (col % innerWidth == 0) result.Add(true);
                result.Add(_bits[row, col] ?? false);
                if (col % innerWidth == innerWidth - 1) result.Add(row % 2 == 0);
            }
            if (row % innerHeight == innerHeight - 1)
                for (int col = 0; col < outer; col++) result.Add(true);
        }
        return result;
    }
}
