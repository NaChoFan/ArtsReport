using System.Text;

namespace ArtsReport.Mcp;

/// <summary>按字节限制stdio请求行；超限后排空本行，后续合法请求仍可处理。</summary>
internal sealed class McpLineReader(Stream stream)
{
    private const int MaximumBytes = 8 * 1024 * 1024;
    private readonly byte[] _buffer = new byte[8192];
    private int _offset;
    private int _count;

    internal async Task<(string? Content, string? Error)> ReadAsync()
    {
        using MemoryStream line = new();
        bool oversized = false;
        while (true)
        {
            if (_offset == _count)
            {
                _count = await stream.ReadAsync(_buffer);
                _offset = 0;
                if (_count == 0)
                {
                    if (line.Length == 0 && !oversized) return (null, null);
                    return Decode(line, oversized);
                }
            }
            int newline = Array.IndexOf(_buffer, (byte)'\n', _offset, _count - _offset);
            int end = newline < 0 ? _count : newline;
            int length = end - _offset;
            if (line.Length + length > MaximumBytes) oversized = true;
            if (!oversized) line.Write(_buffer, _offset, length);
            _offset = end + (newline < 0 ? 0 : 1);
            if (newline >= 0) return Decode(line, oversized);
        }
    }

    private static (string? Content, string? Error) Decode(MemoryStream line, bool oversized)
    {
        if (oversized) return (null, "请求超过8MiB，已丢弃本行。");
        try { return (new UTF8Encoding(false, true).GetString(line.GetBuffer(), 0, checked((int)line.Length)), null); }
        catch (DecoderFallbackException) { return (null, "请求包含无效UTF8字节。"); }
    }
}
