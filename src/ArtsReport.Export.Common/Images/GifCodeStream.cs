namespace ArtsReport.Export.Common.Images;

/// <summary>将单帧调色板索引转换为小端位流及长度不超过 255 字节的数据块。</summary>
internal sealed class GifCodeStream
{
    private readonly BinaryWriter _writer;
    private readonly Dictionary<int, int> _dictionary = new(4096);
    private readonly byte[] _block = new byte[255];
    private int _used, _bits, _bitCount;
    private int _width = 9, _prefix = -1;

    /// <summary>在首个像素前写入字典重置码。</summary>
    /// <param name="writer">已写完最小码长的 GIF 输出流，生命周期由调用方管理。</param>
    internal GifCodeStream(BinaryWriter writer)
    {
        _writer = writer;
        Put(256);
    }

    /// <summary>合并最长已知前缀，字典耗尽时回到九位编码。</summary>
    /// <param name="index">范围为 0 至 255 的调色板下标。</param>
    internal void Add(int index)
    {
        if (_prefix < 0) { _prefix = index; return; }
        int key = _prefix * 256 + index;
        if (_dictionary.TryGetValue(key, out int value)) { _prefix = value; return; }
        Put(_prefix);
        int next = _dictionary.Count + 258;
        // 解码器在读取下一个前缀时才会补入当前字典条目，码宽在发出本前缀后增长。
        if (next == 4096)
        {
            Put(256);
            _dictionary.Clear();
            _width = 9;
        }
        else
        {
            if (next == (1 << _width)) _width++;
            _dictionary.Add(key, next);
        }
        _prefix = index;
    }

    /// <summary>写出剩余前缀、结束码、尾部不足八位的数据和零长度结束块。</summary>
    internal void Finish()
    {
        if (_prefix >= 0) Put(_prefix);
        if (_dictionary.Count + 258 == (1 << _width) && _width < 12) _width++;
        Put(257);
        if (_bitCount != 0) _block[_used++] = (byte)_bits;
        if (_used > 0) Flush();
        _writer.Write((byte)0);
    }

    /// <summary>按当前码宽写入，低位先输出，满块立即提交。</summary>
    /// <param name="code">像素、字典下标或 GIF 控制码。</param>
    private void Put(int code)
    {
        _bits |= code << _bitCount;
        _bitCount += _width;
        while (_bitCount >= 8)
        {
            _block[_used++] = (byte)_bits;
            if (_used == 255) Flush();
            _bits >>= 8;
            _bitCount -= 8;
        }
    }

    /// <summary>只提交当前已填充的子块，复用同一缓冲区。</summary>
    private void Flush()
    {
        _writer.Write((byte)_used);
        _writer.Write(_block, 0, _used);
        _used = 0;
    }
}
