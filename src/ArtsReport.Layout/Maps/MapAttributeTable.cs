using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace ArtsReport.Layout.Maps;

/// <summary>解析 SHP 配套的 DBF 字段描述表。仅接受可直接解码的定长字段，不加载外部备注文件。</summary>
internal sealed class MapAttributeTable
{
    private readonly ReadOnlyMemory<byte> _records;
    private readonly int _width;
    private readonly Encoding _encoding;
    private readonly List<(string Name, int Length)> _fields = [];

    /// <summary>验证字段边界与所有记录的总长度。重复列名或不支持的字段须在导入前处理。</summary>
    internal MapAttributeTable(ReadOnlyMemory<byte> data, Encoding encoding)
    {
        var header = data.Span;
        if (header.Length < 33 || header[0] != 3) throw new InvalidDataException("请使用不带备注的 dBASE III 属性表。");
        _encoding = encoding;
        Count = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        int start = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
        _width = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
        if (start < 33 || start > header.Length || (start - 33) % 32 != 0 || header[start - 1] != 13 ||
            Count is < 0 or > 5000 || _width <= 1 || start + (long)Count * _width > header.Length)
            throw new InvalidDataException("DBF 属性表的记录数量、表头或长度无效。");
        _records = data[start..];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int offset = 32; offset < start - 1; offset += 32)
        {
            var field = header.Slice(offset, 32);
            string name = encoding.GetString(field[..11]).TrimEnd('\0', ' ');
            if (name.Length == 0 || name.Any(char.IsControl) || !names.Add(name) || field[16] == 0 || !"CNFLD".Contains((char)field[11]))
                throw new InvalidDataException("DBF 属性列重名、名称无效或使用了不支持的数据类型。");
            _fields.Add((name, field[16]));
        }
        if (1 + _fields.Sum(f => f.Length) != _width) throw new InvalidDataException("DBF 的字段长度总和与记录宽度不符。");
    }

    /// <summary>包含删除标记的原始记录总数。</summary>
    internal int Count { get; }

    /// <summary>删除的属性记录仍占用一个图形索引，不能使后续图形错位。</summary>
    internal bool Deleted(int index) => index < Count && _records.Span[index * _width] is 32 or 42
        ? _records.Span[index * _width] == 42 : throw new InvalidDataException("DBF 索引越界或删除标记无效。");

    /// <summary>按显示字符串保存，避免邮编或空间键的前导零被自动丢弃。</summary>
    internal void Write(int index, Utf8JsonWriter writer)
    {
        int offset = index * _width + 1;
        foreach (var (name, length) in _fields)
        {
            writer.WriteString(name, _encoding.GetString(_records.Span.Slice(offset, length)).Trim('\0', ' '));
            offset += length;
        }
    }
}
