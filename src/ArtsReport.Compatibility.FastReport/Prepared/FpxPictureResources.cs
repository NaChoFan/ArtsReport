using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Imaging;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>本次恢复的原生图片资源引用；按索引惰性解码并缓存同一Data URL，不获取Source/ImageLocation网址。</summary>
internal sealed class FpxPictureResources
{
    private readonly XElement[] _sections;
    private readonly XElement[] _items;
    private readonly Dictionary<int, string> _resolved = [];
    private readonly Dictionary<string, string> _watermarks = new(ReferenceEqualityComparer.Instance);
    private long _decodedBytes;

    internal FpxPictureResources(XElement root)
    {
        _sections = root.Elements("blobstore").ToArray();
        _items = _sections.SelectMany(section => section.Elements()).ToArray();
    }

    internal bool FullyMapped => _sections.Length <= 1 && _sections.All(section => !section.HasAttributes && string.IsNullOrWhiteSpace(section.Value)) && _resolved.Count == _items.Length;

    /// <summary>从已经校验的共享资源中提取静态 PNG，多个页面引用同一张大图时只保留一份裸 Base64。</summary>
    /// <param name="node">只允许通过有效 ImageIndex 引用已有资源的页面水印。</param>
    /// <returns>供 HTML 和 PDF 共用的不带 Data URL 前缀的 PNG 内容。</returns>
    /// <exception cref="InvalidDataException">资源不存在、非 PNG、无效或超过文档图片预算。</exception>
    internal string ResolveWatermark(FpxPreparedXmlNode node)
    {
        string source = Resolve(node);
        if (_watermarks.TryGetValue(source, out string? cached)) return cached;
        const string prefix = "data:image/png;base64,";
        if (!source.StartsWith(prefix, StringComparison.Ordinal)) throw FpxDiagnostics.At("FPX页面水印需要有效的静态PNG资源", node);
        string base64 = source[prefix.Length..];
        _watermarks.Add(source, base64);
        return base64;
    }

    internal string Resolve(FpxPreparedXmlNode node)
    {
        string? value = FpxValues.Text(node, "ImageIndex"), inline = FpxValues.Text(node, "Image");
        int index = -1;
        if (value is not null && (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) || index < -1))
            throw FpxDiagnostics.At("FPX图片资源索引无效", node);
        if (index >= 0)
        {
            if (!string.IsNullOrEmpty(inline)) throw FpxDiagnostics.At("FPX图片同时声明内联内容与资源索引", node);
            if (_sections.Length != 1 || index >= _items.Length) throw FpxDiagnostics.At("FPX图片资源索引越界或资源分区重复", node);
            if (_resolved.TryGetValue(index, out string? cached)) return cached;
            XElement item = _items[index];
            if (item.Name != "item" || item.HasElements || !string.IsNullOrWhiteSpace(item.Value) || item.Attributes().Any(attribute => attribute.Name != "Stream" && attribute.Name != "Source"))
                throw FpxDiagnostics.At("FPX图片资源结构尚未支持", item);
            string source = Decode((string?)item.Attribute("Stream") ?? throw FpxDiagnostics.At("FPX图片资源缺少Stream", item), node);
            _resolved.Add(index, source); return source;
        }
        if (!string.IsNullOrEmpty(inline)) return Decode(inline, node);
        if (!string.IsNullOrWhiteSpace(FpxValues.Text(node, "ImageLocation"))) throw FpxDiagnostics.At("FPX图片缺少嵌入内容，不能重新读取外部来源", node);
        return "";
    }

    private string Decode(string base64, FpxPreparedXmlNode node)
    {
        try
        {
            byte[] bytes = DecodeBase64(base64);
            if (_decodedBytes + bytes.Length > 16 * 1024 * 1024) throw new InvalidDataException("FPX图片解码字节总量超过16MiB。");
            string mime = PictureRasterValidator.Validate(bytes); _decodedBytes += bytes.Length;
            return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
        }
        catch (InvalidDataException error) { throw FpxDiagnostics.At(error.Message, node, error); }
    }

    internal static byte[] DecodeBase64(string base64)
    {
        // 先按有效字符估算实际解码上限，不为恶意长Base64直接分配大缓冲；空白也仍受外层XML预算约束。
        long length = base64.Count(character => character is not (' ' or '\r' or '\n' or '\t'));
        if (length == 0 || length > (8L * 1024 * 1024 + 2) / 3 * 4) throw new InvalidDataException("FPX图片Base64为空或超过8MiB编码预算。");
        try { return Convert.FromBase64String(base64); }
        catch (FormatException error) { throw new InvalidDataException("FPX图片Base64格式无效。", error); }
    }

    internal static string InlineBase64(string source)
    {
        if (source.Length == 0) return "";
        int comma = source.IndexOf(',');
        if (comma < 0 || !source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) || !source[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("准备图片必须是已嵌入Data URL，保存FPX不重新读取路径或网址。");
        byte[] bytes = DecodeBase64(source[(comma + 1)..]); string mime = PictureRasterValidator.Validate(bytes);
        if (!source[..comma].Equals("data:" + mime + ";base64", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("准备图片MIME与实际编码不一致。");
        return Convert.ToBase64String(bytes);
    }
}
