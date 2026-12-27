using ArtsReport.Rendering;
using WpfReport = ArtsReport.Wpf.Report;

namespace FastReport.Export.Pdf;

/// <summary>旧桌面入口的 PDF 导出配置，使用产品的矢量渲染器和原子文件提交。</summary>
public sealed class PDFExport : IDisposable
{
    private bool _disposed;

    /// <summary>导出当前准备快照，不重新执行数据读取或报表脚本。</summary>
    /// <param name="report">已准备的产品报表，所有权由调用方保留。</param>
    /// <param name="path">已排除原模板的目标路径，父目录须存在。</param>
    /// <returns>PDF 文件提交完成的任务。渲染失败时保留原目标。</returns>
    internal Task WriteAsync(WpfReport report, string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var options = new ArtsReport.Export.Pdf.PdfExportOptions { UseLegacyPageFooterLineBounds = true };
        return report.ExportAsync(RenderFormat.Pdf, path, options, CancellationToken.None);
    }

    /// <summary>结束当前导出器的使用，不删除已经写出的 PDF。</summary>
    public void Dispose() => _disposed = true;
}
