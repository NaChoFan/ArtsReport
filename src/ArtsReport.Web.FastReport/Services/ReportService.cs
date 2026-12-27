using System.Text.Encodings.Web;
using FastReport.Export.Image;

namespace FastReport.Web.Services;

/// <summary>以独立文档隔离预览样式，避免影响宿主菜单和弹窗。</summary>
internal sealed class ReportService : IReportService, IPrintService
{
    /// <inheritdoc />
    public Task<string> GetReportAsync(WebReport report, GetReportServiceParams query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string html = report.Report.Prepared.Content;
        if (string.Equals(query.RenderBody, "yes", StringComparison.OrdinalIgnoreCase))
            html = $"<iframe title=\"报表预览\" sandbox=\"\" style=\"width:100%;height:60vh;border:0\" srcdoc=\"{HtmlEncoder.Default.Encode(html)}\"></iframe>";
        return Task.FromResult(html);
    }

    /// <inheritdoc />
    public byte[] ExportPng(WebReport report)
    {
        using var buffer = new MemoryStream();
        report.Report.Export(new ImageExport(), buffer);
        return buffer.ToArray();
    }
}
