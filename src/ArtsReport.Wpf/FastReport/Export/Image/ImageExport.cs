using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using WpfReport = ArtsReport.Wpf.Report;

namespace FastReport.Export.Image;

/// <summary>将准备结果按物理页导出为独立的 PNG 文件，适用于旧桌面宿主的图片传递流程。</summary>
public sealed class ImageExport : IDisposable
{
    private bool _disposed;

    /// <summary>横纵分辨率，单位为每英寸像素数，默认 96。导出时要求正整数且每页不超过产品像素预算。</summary>
    public int Resolution { get; set; } = (int)LayoutUnitConverter.DefaultDpi;

    /// <summary>本次全部成功后按页码排列的绝对路径。失败时为空，导出器释放后文件由调用方管理。</summary>
    public IReadOnlyList<string> GeneratedFiles { get; private set; } = Array.Empty<string>();

    /// <summary>在校验本次报表及文件目标前撤销上次清单，不删除已移交给宿主的文件。</summary>
    internal void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        GeneratedFiles = Array.Empty<string>();
    }

    /// <summary>逐页绘制并原子创建新文件，失败时仅撤销本次创建的页面。</summary>
    /// <param name="report">已准备的产品报表，保留原始页面及组件输出条件。</param>
    /// <param name="path">首张图片目标路径，后续页在扩展名前追加点号及页码。</param>
    /// <returns>全部页面落盘的任务。遇到同名文件时抛出异常，不替换已有文件。</returns>
    internal async Task WriteAsync(WpfReport report, string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var pages = report.PreparedPages?.Pages;
        if (pages is null || pages.Count == 0) throw new InvalidOperationException("报表没有可导出的准备页。");
        var options = new PngPageOptions { Resolution = Resolution, UseLegacyPaperPixels = true };
        var files = new List<string>(pages.Count);
        try
        {
            for (int index = 0; index < pages.Count; index++)
            {
                string file = index == 0 ? path : Path.ChangeExtension(path, $"{index + 1}.png");
                var result = await RenderPageAsync(pages[index], options, RenderPurpose.Export).ConfigureAwait(false);
                // 提交时才判断是否重名，避免预检查后误覆盖外部刚写入的文件。
                await WpfReport.WriteFileAtomicallyAsync(file, result.Content, CancellationToken.None, File.Move).ConfigureAwait(false);
                files.Add(file);
            }
            GeneratedFiles = files.AsReadOnly();
        }
        catch
        {
            foreach (string file in files)
            {
                try { File.Delete(file); }
                catch (IOException) { /* 被占用时保留文件，由宿主清理临时目录，优先传播原导出错误。 */ }
                catch (UnauthorizedAccessException) { /* 权限改变后不强行删除。 */ }
            }
            throw;
        }
    }

    /// <summary>绘制单张纸面，预览、打印与导出共享物理尺寸规则，各自按输出用途选择内容。</summary>
    /// <param name="page">当前准备结果中的一张物理页，绘制不会修改页面。</param>
    /// <param name="options">当前作业的固定分辨率。</param>
    /// <param name="purpose">决定采用预览、打印或导出条件。</param>
    /// <param name="cancellationToken">取消时停止逐组件绘制，不回写模板或打印设置。</param>
    /// <returns>带有物理密度信息且不含展示间距的 PNG。</returns>
    internal static Task<RenderResult> RenderPageAsync(ReportLayoutPage page, PngPageOptions options, RenderPurpose purpose,
        CancellationToken cancellationToken = default) =>
        new PngReportExporter().RenderAsync(new RenderContext
        {
            Format = RenderFormat.Png,
            FormatOptions = options,
            Purpose = purpose,
            LayoutDocument = new ReportLayoutDocument { Pages = [page] }
        }, cancellationToken);

    /// <summary>结束当前导出器的使用，已移交的图片继续由宿主管理。</summary>
    public void Dispose() => _disposed = true;
}
