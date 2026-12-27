using System.Text;

namespace ArtsReport.Serialization;

/// <summary>模板字符串传输解码；不解析模型或执行代码，不对未知二进制尝试解密或递归展开。</summary>
internal static class ReportTemplateStringPayload
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static async Task<MemoryStream> DecodeAsync(string content, int maximumBytes, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(content); token.ThrowIfCancellationRequested();
        if (maximumBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes), "模板字节上限须大于0。");
        if (content.Length == 0 || content.Length > 2L * maximumBytes + 4)
            throw new ReportTemplateSerializationException("模板字符串为空或超过传输上限。");
        byte[] bytes;
        try
        {
            if (LooksLikeText(content))
            {
                if (StrictUtf8.GetByteCount(content) > maximumBytes) throw new ReportTemplateSerializationException("模板正文超过字节上限。");
                bytes = StrictUtf8.GetBytes(content);
            }
            else
            {
                int capacity = (int)Math.Min(maximumBytes, content.Length / 4L * 3);
                byte[] decoded = new byte[capacity];
                if (!Convert.TryFromBase64String(content, decoded, out int written) || written == 0)
                    throw new ReportTemplateSerializationException("模板Base64格式无效或超过字节上限。");
                bytes = decoded.AsSpan(0, written).ToArray();
            }
        }
        catch (EncoderFallbackException error) { throw new ReportTemplateSerializationException("模板字符串不是有效的UTF8文本。", error); }
        token.ThrowIfCancellationRequested();
        if (bytes.Length < 2 || bytes[0] != 0x1F || bytes[1] != 0x8B) return new(bytes, false);
        return await DecompressAsync(bytes, maximumBytes, token).ConfigureAwait(false);
    }

    private static async Task<MemoryStream> DecompressAsync(byte[] bytes, int maximumBytes, CancellationToken token)
    {
        try
        {
            return await BoundedGzipPayload.DecompressAsync(bytes, bytes.Length, maximumBytes, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            throw new ReportTemplateSerializationException("模板Gzip内容损坏或不是受支持的正文承载。", error);
        }
    }

    // Span局部只在同步辅助函数中使用，不为.NET8目标额外引入“async中ref struct局部”的语言版本要求。
    private static bool LooksLikeText(string content)
    {
        ReadOnlySpan<char> prefix = content.AsSpan().TrimStart();
        if (prefix.Length > 0 && prefix[0] == '\uFEFF') prefix = prefix[1..].TrimStart();
        return prefix.Length > 0 && prefix[0] is '{' or '[' or '<';
    }
}
