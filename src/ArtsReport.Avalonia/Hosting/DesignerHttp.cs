using System.Net.Http.Headers;
using System.Text;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>处理设计器静态站点所需的 HTTP/1.1 读取请求及单区间下载，每次响应后关闭连接。</summary>
internal static class DesignerHttp
{
    /// <summary>只接受发送给当前回环端口的 GET 和 HEAD，按未压缩字节返回资源及范围信息。</summary>
    /// <param name="stream">单条本地连接的双向流，调用方拥有其生命周期。</param>
    /// <param name="authority">当前窗口绑定的地址及端口。</param>
    /// <param name="assets">随窗口创建的已知资源集合。</param>
    /// <param name="token">本次请求超时或窗口关闭时取消。</param>
    /// <returns>发送响应或连接已关闭时完成。</returns>
    internal static async Task ServeAsync(Stream stream, string authority, DesignerAssets assets, CancellationToken token)
    {
        string? header = await ReadHeaderAsync(stream, token).ConfigureAwait(false);
        if (header == null) return;
        string[] lines = header.Split("\r\n");
        string[] request = lines[0].Split(' ');
        string? host = null, range = null;
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line[..colon];
            if (key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                host = host == null ? line[(colon + 1)..].Trim() : string.Empty;
            if (key.Equals("Range", StringComparison.OrdinalIgnoreCase))
                range = range == null ? line[(colon + 1)..].Trim() : string.Empty;
        }

        if (request.Length != 3 || request[2] is not ("HTTP/1.1" or "HTTP/1.0") || host != authority)
        {
            await WriteHeaderAsync(stream, "400 Bad Request", 0, "", token).ConfigureAwait(false);
            return;
        }
        if (request[0] is not ("GET" or "HEAD"))
        {
            await WriteHeaderAsync(stream, "405 Method Not Allowed", 0, "Allow: GET, HEAD\r\n", token).ConfigureAwait(false);
            return;
        }

        string path = Uri.UnescapeDataString(request[1].Split('?', 2)[0]);
        if (path == "/") path = "/index.html";
        byte[]? bytes = await assets.GetAsync(path, token).ConfigureAwait(false);
        if (bytes == null)
        {
            await WriteHeaderAsync(stream, "404 Not Found", 0, "", token).ConfigureAwait(false);
            return;
        }

        // dotnet.native.wasm 的启动脚本会逐段拼接并按 blazor.boot.json 校验，末段允许超过文件结尾。
        int offset = 0, count = bytes.Length;
        string status = "200 OK";
        string fields = $"Content-Type: {DesignerAssets.ContentType(path)}\r\nAccept-Ranges: bytes\r\n";
        if (range != null && request[0] == "GET")
        {
            if (!TrySelectRange(range, bytes.Length, out offset, out count))
            {
                await WriteHeaderAsync(stream, "416 Range Not Satisfiable", 0,
                    $"Content-Range: bytes */{bytes.Length}\r\n", token).ConfigureAwait(false);
                return;
            }
            fields += $"Content-Range: bytes {offset}-{offset + count - 1}/{bytes.Length}\r\n";
            status = "206 Partial Content";
        }
        await WriteHeaderAsync(stream, status, count, fields, token).ConfigureAwait(false);
        if (request[0] == "GET") await stream.WriteAsync(bytes.AsMemory(offset, count), token).ConfigureAwait(false);
    }

    /// <summary>限制请求头为 16 KiB，不接收请求正文或后续流水线请求。</summary>
    /// <param name="stream">当前连接。</param>
    /// <param name="token">本次连接的超时和关闭信号。</param>
    /// <returns>不含结尾空行的请求头，断开或超限时为空。</returns>
    private static async Task<string?> ReadHeaderAsync(Stream stream, CancellationToken token)
    {
        byte[] buffer = new byte[16 * 1024];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
            int end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return Encoding.ASCII.GetString(buffer, 0, end);
        }
        await WriteHeaderAsync(stream, "431 Request Header Fields Too Large", 0, "", token).ConfigureAwait(false);
        return null;
    }

    /// <summary>解析单个字节区间，支持指定起止、从某一位置读至末尾及后缀读取。</summary>
    /// <param name="value">浏览器发送的 Range 值。</param>
    /// <param name="length">原始文件的字节数。</param>
    /// <param name="offset">从零开始的首字节下标。</param>
    /// <param name="count">可读的实际字节数。</param>
    /// <returns>仅在区间合法并命中文件时返回真。</returns>
    private static bool TrySelectRange(string value, int length, out int offset, out int count)
    {
        offset = count = 0;
        if (!RangeHeaderValue.TryParse(value, out var header) || header.Ranges.Count != 1 ||
            !header.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase)) return false;
        var item = header.Ranges.Single();
        long start = item.From ?? Math.Max(0, length - item.To!.Value);
        long end = item.From == null ? length - 1L : Math.Min(length - 1L, item.To ?? long.MaxValue);
        if (start > end) return false;
        offset = (int)start;
        count = (int)(end - start + 1);
        return true;
    }

    /// <summary>输出固定响应头。资源随本机客户端升级，禁止 WebView 复用旧版本缓存。</summary>
    /// <param name="stream">当前连接。</param>
    /// <param name="status">协议状态及原因。</param>
    /// <param name="length">实体的字节数，HEAD 同样报告 GET 的长度。</param>
    /// <param name="fields">由本地资源类型和范围生成的附加响应头。</param>
    /// <param name="token">本次请求的取消信号。</param>
    /// <returns>响应头写入完成的异步操作。</returns>
    private static ValueTask WriteHeaderAsync(Stream stream, string status, int length, string fields, CancellationToken token)
    {
        string header = $"HTTP/1.1 {status}\r\nConnection: close\r\nCache-Control: no-store, no-cache\r\n" +
            $"X-Content-Type-Options: nosniff\r\nContent-Length: {length}\r\n{fields}\r\n";
        return stream.WriteAsync(Encoding.ASCII.GetBytes(header), token);
    }
}
