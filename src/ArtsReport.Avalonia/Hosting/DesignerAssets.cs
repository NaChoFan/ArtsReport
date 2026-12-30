using System.IO.Compression;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>设计窗口独占的只读资源索引。只把已安装的前端静态文件映射到本地 URL。</summary>
internal sealed class DesignerAssets
{
    private const string NativeRuntime = "/_framework/dotnet.native.wasm";
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly Lazy<Task<byte[]>> _runtime;

    /// <summary>为原版目录和精简目录登记相同的逻辑路径，跳过目录链接、压缩副本及非前端文件。</summary>
    /// <param name="root">应用目录内的 designer 文件夹。</param>
    /// <param name="lifetime">随窗口关闭取消共享运行时解码，单个请求超时不影响其他分段。</param>
    /// <exception cref="DirectoryNotFoundException">缺少设计器入口、启动清单或运行时。</exception>
    internal DesignerAssets(string root, CancellationToken lifetime)
    {
        if (!Directory.Exists(root) || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new DirectoryNotFoundException("找不到设计器资源目录。");

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        foreach (string file in Directory.EnumerateFiles(root, "*", options))
        {
            lifetime.ThrowIfCancellationRequested();
            string path = "/" + Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            bool compressed = path.EndsWith(".br", StringComparison.Ordinal);
            string url = compressed ? path[..^3] : path;
            if (ContentType(url) == null) continue;

            // 全量部署保留原件优先级。精简包的 Brotli 文件在浏览器侧仍使用原始文件名。
            if (!compressed || !_files.ContainsKey(url)) _files[url] = file;
        }

        if (!_files.ContainsKey("/index.html") || !_files.ContainsKey("/_framework/blazor.boot.json")
            || !_files.TryGetValue(NativeRuntime, out string? runtime))
            throw new DirectoryNotFoundException("设计器目录不完整，缺少入口、启动清单或 WASM 运行时。");

        // 运行时由启动脚本按 256 KiB 分段请求。只缓存这一份，避免每个区间都从头解压。
        _runtime = new Lazy<Task<byte[]>>(() => ReadAsync(runtime, lifetime));
    }

    /// <summary>按原始扩展名识别 WebView 能够加载的文件类型，未知类型不对外提供。</summary>
    /// <param name="path">不带压缩后缀的资源路径。</param>
    /// <returns>响应的 MIME 类型，未登记的文件返回空值。</returns>
    internal static string? ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wasm" => "application/wasm",
        ".dat" or ".pdb" or ".bin" => "application/octet-stream",
        ".js" or ".mjs" => "text/javascript",
        ".json" or ".map" => "application/json",
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css",
        ".txt" => "text/plain; charset=utf-8",
        ".ico" => "image/x-icon",
        ".png" => "image/png",
        ".svg" => "image/svg+xml",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".woff" => "font/woff",
        ".woff2" => "font/woff2",
        ".ttf" => "font/ttf",
        _ => null
    };

    /// <summary>通过预建索引查找资源，不将来自网络的路径拼接到本地文件系统。</summary>
    /// <param name="path">已从请求中剥离查询串的逻辑路径。</param>
    /// <param name="token">本次 HTTP 请求的取消信号。</param>
    /// <returns>用于启动清单校验或范围响应的未压缩原始字节，不存在时返回空值。</returns>
    internal async Task<byte[]?> GetAsync(string path, CancellationToken token)
    {
        if (!_files.TryGetValue(path, out string? file)) return null;
        return path == NativeRuntime
            ? await _runtime.Value.WaitAsync(token).ConfigureAwait(false)
            : await ReadAsync(file, token).ConfigureAwait(false);
    }

    /// <summary>从已安装文件读取设计器资源，Brotli 仅用作磁盘存储格式，解码后不回写应用目录。</summary>
    /// <param name="file">资源索引中记录的实际文件路径。</param>
    /// <param name="token">取消磁盘读取和解压。</param>
    /// <returns>与构建时原件一致的字节数组。</returns>
    private static async Task<byte[]> ReadAsync(string file, CancellationToken token)
    {
        if (!file.EndsWith(".br", StringComparison.Ordinal))
            return await File.ReadAllBytesAsync(file, token).ConfigureAwait(false);

        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
        await using var decoder = new BrotliStream(input, CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        await decoder.CopyToAsync(buffer, token).ConfigureAwait(false);
        return buffer.ToArray();
    }
}
