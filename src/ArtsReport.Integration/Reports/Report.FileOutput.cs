namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>模板与导出器共用同目录临时文件。写入完成才提交，失败只清理临时文件。</summary>
    /// <param name="path">由宿主授权且父目录已存在的目标文件。</param>
    /// <param name="content">已生成的完整文件内容。</param>
    /// <param name="cancellationToken">提交前有效的取消令牌。</param>
    /// <param name="commit">传入临时路径和目标路径的提交操作，默认允许替换，分页图片仅允许创建。</param>
    /// <returns>文件提交任务，写入或提交失败时向调用方传播异常。</returns>
    internal static async Task WriteFileAtomicallyAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken, Action<string, string>? commit = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Guid.NewGuid().ToString("N") + ".artsreport.pending");
        try
        {
            await using (FileStream file = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await file.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (commit is null) File.Move(temporary, destination, true);
            else commit(temporary, destination);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { /* 仅本次临时文件占用时保留，不覆盖原始错误。 */ }
            catch (UnauthorizedAccessException) { /* 外部权限变化时保留本次临时文件。 */ }
        }
    }
}
