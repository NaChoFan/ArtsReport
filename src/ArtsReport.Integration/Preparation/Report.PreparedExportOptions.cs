using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Rendering;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>按本次格式选项消费已准备快照，不重查/执行脚本；选项不保存在实例或共享导出器中。</summary>
    /// <param name="format">目标格式。</param>
    /// <param name="formatOptions">该格式的正式选项对象，例如XlsxExportOptions；null沿用默认策略，具体类型由对应导出器消费。</param>
    /// <param name="cancellationToken">本次合作取消；显式三参数避免default令牌与选项歧义。</param>
    /// <returns>已准备页面的渲染结果。</returns>
    public Task<RenderResult> RenderPreparedAsync(RenderFormat format, object? formatOptions, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        (ReportLayoutDocument layout, FpxReportInfo info) = GetPreparedSnapshot();
        return RenderLayoutAsync(CreateRenderContext(layout, format, info, formatOptions), cancellationToken);
    }

    /// <summary>按本次格式选项导出到宿主流当前位置；成功渲染才写，不关闭/清空流，不隐式Prepare。</summary>
    /// <param name="format">目标格式。</param>
    /// <param name="stream">调用方拥有的输出流，写入失败可能留下部分字节。</param>
    /// <param name="formatOptions">单次格式策略，null使用默认值。</param>
    /// <param name="cancellationToken">本次合作取消令牌。</param>
    /// <returns>导出完成任务。</returns>
    public async Task ExportAsync(RenderFormat format, Stream stream, object? formatOptions, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(stream);
        RenderResult result = await RenderPreparedAsync(format, formatOptions, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(result.Content, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按本次格式选项导出到文件，渲染成功后复用原子提交；不修改实例选项或业务准备快照。</summary>
    /// <param name="format">目标格式。</param>
    /// <param name="path">宿主批准的目标路径。</param>
    /// <param name="formatOptions">单次格式策略，null使用默认值。</param>
    /// <param name="cancellationToken">本次合作取消令牌。</param>
    /// <returns>导出完成任务。</returns>
    public async Task ExportAsync(RenderFormat format, string path, object? formatOptions, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(path);
        RenderResult result = await RenderPreparedAsync(format, formatOptions, cancellationToken).ConfigureAwait(false);
        await WriteFileAtomicallyAsync(path, result.Content, cancellationToken).ConfigureAwait(false);
    }
}
