using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>在当前导出中统一管理 XML、媒体条目与文稿资源预算。</summary>
internal sealed class PresentationPackage(ZipArchive archive, RenderFormat format, CancellationToken token)
{
    private long _mediaBytes;
    private int _drawings;
    private int _characters;

    /// <summary>本次导出需要响应的取消令牌。</summary>
    internal CancellationToken Token => token;

    /// <summary>按包内路径登记的媒体和媒体类型。</summary>
    internal Dictionary<string, string> Images { get; } = new(StringComparer.Ordinal);

    /// <summary>写入无 BOM 的 UTF-8 XML，不添加会干扰连续空格的缩进。</summary>
    /// <param name="path">部件路径。</param>
    /// <param name="root">部件文档元素。</param>
    internal void Xml(string path, XElement root)
    {
        token.ThrowIfCancellationRequested();
        using var stream = archive.CreateEntry(path, CompressionLevel.Fastest).Open();
        using var writer = XmlWriter.Create(stream, new() { Encoding = new UTF8Encoding(false) });
        root.Save(writer);
    }

    /// <summary>写入已编码的不可压缩媒体或必须原样存储的首项。</summary>
    /// <param name="path">部件路径。</param>
    /// <param name="bytes">完整内容。</param>
    internal void Store(string path, ReadOnlySpan<byte> bytes)
    {
        token.ThrowIfCancellationRequested();
        using var stream = archive.CreateEntry(path, CompressionLevel.NoCompression).Open();
        stream.Write(bytes);
    }

    /// <summary>按物理资源编号生成内部文件名，外部图片地址不会进入包内。</summary>
    /// <param name="data">已编码的位图。</param>
    /// <param name="extension">验证过的 PNG 或 JPEG 后缀。</param>
    /// <returns>从包根目录开始的相对路径。</returns>
    internal string Image(byte[] data, string extension = "png")
    {
        _mediaBytes += data.Length;
        if (_mediaBytes > 128 * 1024 * 1024) throw new ReportRenderingException("演示文稿嵌入图片总量超过 128 MiB。");
        string folder = format == RenderFormat.Pptx ? "ppt/media" : "Pictures";
        string path = $"{folder}/image{Images.Count + 1}.{extension}";
        Images.Add(path, extension == "png" ? "image/png" : "image/jpeg");
        Store(path, data);
        return path;
    }

    /// <summary>按展开后的对象数与字符总量限制单次导出。</summary>
    /// <param name="drawing">待加入幻灯片的可编辑对象。</param>
    internal void Count(SlideDrawing drawing)
    {
        token.ThrowIfCancellationRequested();
        int length = drawing.Text?.Length ?? 0;
        if (++_drawings > 100_000 || length > 8_000_000 - _characters)
            throw new ReportRenderingException("演示文稿对象数超过 10 万或文字长度超过 800 万。");
        _characters += length;
    }

    /// <summary>清除 XML 1.0 禁止的控制字符并保留合法代理对。</summary>
    /// <param name="value">报表文字或元数据。</param>
    /// <returns>可作为文本节点或属性的字符串。</returns>
    internal static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        StringBuilder result = new(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
            if (rune.Value > char.MaxValue || XmlConvert.IsXmlChar((char)rune.Value)) result.Append(rune);
        return result.ToString();
    }
}
