namespace ArtsReport.Rendering.Transport;

/// <summary>
/// 提供本地或共享文件系统原子写入传输能力，支持基准目录隔离以防路径穿越。
/// </summary>
public sealed class FileSystemReportTransport : IReportTransport
{
    private readonly string? _allowedRootDirectory;

    /// <summary>
    /// 初始化 <see cref="FileSystemReportTransport"/> 类的新实例。
    /// </summary>
    /// <param name="allowedRootDirectory">可选受限根目录；设置后目标路径必须位于该目录内。</param>
    public FileSystemReportTransport(string? allowedRootDirectory = null)
    {
        _allowedRootDirectory = string.IsNullOrWhiteSpace(allowedRootDirectory)
            ? null
            : Path.GetFullPath(allowedRootDirectory);
    }

    /// <inheritdoc />
    public string Name => "FileSystem";

    /// <inheritdoc />
    public async Task<ReportTransportResult> SendAsync(RenderResult renderResult, ReportTransportContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderResult);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(context.Target))
        {
            throw new ReportRenderingException("文件系统传输必须指定目标路径或目标目录。");
        }

        string candidatePath = Directory.Exists(context.Target) || context.Target.EndsWith(Path.DirectorySeparatorChar) || context.Target.EndsWith(Path.AltDirectorySeparatorChar)
            ? Path.Combine(context.Target, Path.GetFileName(context.FileName))
            : context.Target;

        string fullPath = Path.GetFullPath(candidatePath);
        if (_allowedRootDirectory is not null)
        {
            string rootWithSep = _allowedRootDirectory.EndsWith(Path.DirectorySeparatorChar)
                ? _allowedRootDirectory
                : _allowedRootDirectory + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new ReportRenderingException("文件系统传输目标路径超出允许的根目录范围。");
            }
        }

        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, renderResult.Content, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }

        return new ReportTransportResult(Name, fullPath, renderResult.Content.Length, DateTimeOffset.UtcNow);
    }
}
