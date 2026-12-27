using System.Security.Cryptography;
using ArtsReport.Imaging;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>只消费准备结果中的嵌入静态位图，按内容在整本工作簿去重；不读取路径或获取网络。</summary>
internal sealed class OdsImageCatalog
{
    private readonly Dictionary<string, OdsImageResource> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OdsImageResource> _resources = new(StringComparer.Ordinal);

    /// <summary>获取本次完整计划用到的唯一包资源。</summary>
    internal IEnumerable<OdsImageResource> Resources => _resources.Values;

    /// <summary>验证有界Data URL并返回共享资源；声明MIME必须与实际编码一致，坏图片不能静默丢失。</summary>
    internal OdsImageResource Resolve(string source)
    {
        if (_sources.TryGetValue(source, out OdsImageResource? cached)) return cached;
        try
        {
            const int maximumBytes = 8 * 1024 * 1024;
            int comma = source.IndexOf(',');
            if (comma < 0 || comma > 64 || !source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
                || !source[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
                || source.Length - comma - 1 > ((maximumBytes + 2) / 3) * 4)
                throw new InvalidDataException("来源必须是有界的已嵌入静态位图Data URL。");
            byte[] content = Convert.FromBase64String(source[(comma + 1)..]);
            // 先完成本机依赖定位，再进入含Skia类型的方法；不会改变PATH或获取系统图形设备。
            NativeGraphicsRuntime.EnsureWindowsLibraries();
            OdsImageResource resource = Decode(content);
            if (!source[..comma].Equals("data:" + resource.Mime + ";base64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("MIME声明与实际位图编码不一致。");
            _sources.Add(source, resource); return resource;
        }
        catch (Exception error) when (error is FormatException or InvalidDataException)
        {
            throw new ReportRenderingException("ODS图片无法导出：" + error.Message);
        }
    }

    /// <summary>直接登记已由内部矢量/图表编码器生成的合法静态位图字节，按内容哈希工作簿级去重。</summary>
    internal OdsImageResource ResolveBytes(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            NativeGraphicsRuntime.EnsureWindowsLibraries();
            return Decode(content);
        }
        catch (Exception error) when (error is FormatException or InvalidDataException)
        {
            throw new ReportRenderingException("ODS图表位图无法导出：" + error.Message);
        }
    }

    /// <summary>复用共享完整解码验证和限额；随后只读尺寸，资源摘要在不同来源和不同页之间共用。</summary>
    private OdsImageResource Decode(byte[] content)
    {
        string mime = PictureRasterValidator.Validate(content);
        string hash = Convert.ToHexString(SHA256.HashData(content));
        if (_resources.TryGetValue(hash, out OdsImageResource? cached)) return cached;
        using SKData data = SKData.CreateCopy(content); using SKCodec codec = SKCodec.Create(data)!;
        string extension = mime switch { "image/png" => "png", "image/jpeg" => "jpg", "image/gif" => "gif", "image/bmp" => "bmp", _ => throw new InvalidDataException("未知静态位图编码。") };
        OdsImageResource resource = new($"Pictures/Image{_resources.Count + 1}.{extension}", mime, content, codec.Info.Width, codec.Info.Height)
        { PhysicalSize = OdsImageDensityReader.Read(content, mime, codec.Info.Width, codec.Info.Height) };
        _resources.Add(hash, resource); return resource;
    }
}
