using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>一次准备保存的图片资源表；按原来源缓存解析、按规范字节去重，多个Logo不重复嵌入或解码。</summary>
internal sealed class FpxPictureWriteResources(FpxReadBudget budget)
{
    private readonly Dictionary<string, int> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _images = new(StringComparer.Ordinal);
    private long _bytes;
    internal XElement Section { get; } = new("blobstore");

    internal int Add(string source)
    {
        if (source.Length == 0) return -1;
        if (_sources.TryGetValue(source, out int index)) return index;
        string base64 = FpxPictureResources.InlineBase64(source);
        if (!_images.TryGetValue(base64, out index))
        {
            long bytes = (long)base64.Length / 4 * 3 - (base64.EndsWith("==", StringComparison.Ordinal) ? 2 : base64.EndsWith('=') ? 1 : 0);
            if (_bytes + bytes > 16 * 1024 * 1024) throw new InvalidDataException("FPX图片解码字节总量超过16MiB。");
            XElement item = new("item", new XAttribute("Stream", base64));
            FpxPreparedLayoutWriter.Count(item, 3, budget);
            index = _images.Count; _images.Add(base64, index); Section.Add(item); _bytes += bytes;
        }
        _sources.Add(source, index); return index;
    }
}
