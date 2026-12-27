using System.Text;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Data;

/// <summary>按准备页面导出纯文本、TeX、DBF 数据或封装已有 HTML。仅对表格和可读内容做文本投影。</summary>
internal sealed class DocumentDataExporter : IReportRenderer
{
    /// <summary>绑定本次导出格式，不保存页面或参数。</summary>
    /// <param name="format">由扩展格式清单选定的文件类型。</param>
    internal DocumentDataExporter(RenderFormat format) => Format = format;

    /// <inheritdoc />
    public RenderFormat Format { get; }

    /// <summary>按用途裁剪后导出，MHT 沿用 HTML 渲染器的过滤、链接和内嵌资源策略。</summary>
    /// <param name="context">已准备文档及本次输出用途。</param>
    /// <param name="cancellationToken">渲染及写行时的取消令牌。</param>
    /// <returns>可下载的文件内容及媒体类型。</returns>
    /// <exception cref="ReportRenderingException">表格超出目标文件能力或未注册对应格式。</exception>
    public async Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (Format == RenderFormat.Mht)
        {
            var html = await new HtmlReportRenderer().RenderAsync(context, cancellationToken).ConfigureAwait(false);
            return new(Format, "message/rfc822", Archive(html.Content, cancellationToken));
        }

        var pages = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages;
        var rows = ReadRows(pages, cancellationToken);
        return Format switch
        {
            RenderFormat.Dbf => new(Format, "application/x-dbf", DbaseTable.Write(rows, cancellationToken)),
            RenderFormat.Txt => new(Format, "text/plain; charset=utf-8", TextDocument.Write(rows, pages.Count, false, cancellationToken)),
            RenderFormat.Tex => new(Format, "application/x-tex", TextDocument.Write(rows, pages.Count, true, cancellationToken)),
            _ => throw new ReportRenderingException("未注册的报表数据输出格式。"),
        };
    }

    /// <summary>抽取同一带内位置相同的文字行为列。表格保持自己的行结构，不访问图片地址、原始数据源或脚本。</summary>
    /// <param name="pages">已过滤的物理页。</param>
    /// <param name="token">逐组件检查取消。</param>
    /// <returns>从 1 起算的物理页号以及每行按显示顺序排列的字段值。</returns>
    private static IEnumerable<(int Page, string[] Fields)> ReadRows(IReadOnlyList<ReportLayoutPage> pages, CancellationToken token)
    {
        for (int i = 0; i < pages.Count; i++)
        foreach (var band in pages[i].Bands)
        {
            List<string> cells = [];
            double? top = null;
            // 同层顺序不能反映不同容器间的行列关系。先统一到纸面坐标，再在整个带内按行、列稳定排序。
            foreach (var (component, _, rowTop) in ProjectCells(band.Components, 0, 0, token)
                         .OrderBy(cell => cell.Top).ThenBy(cell => cell.Left))
            {
                token.ThrowIfCancellationRequested();
                if (cells.Count > 0 && (component.Content is TableLayoutContent || top != rowTop))
                {
                    yield return (i + 1, cells.ToArray());
                    cells.Clear();
                }
                top = rowTop;
                if (component.Content is TableLayoutContent table)
                {
                    foreach (var row in table.Rows)
                    {
                        token.ThrowIfCancellationRequested();
                        yield return (i + 1, row.Cells.Select(c => c.Text ?? string.Empty).ToArray());
                    }
                }
                else if (component.Content is ZipCodeLayoutContent zip) cells.Add(zip.Text);
                else if (component.Content is TextLayoutContent text) cells.Add(text.Text);
                else if (component.Content is not PictureLayoutContent && CsvReportExporter.TryGetText(component.Content, out var value))
                    cells.Add(value);
            }
            if (cells.Count > 0) yield return (i + 1, cells.ToArray());
        }
    }

    /// <summary>按祖先累计偏移展开已过滤的容器、内联子报表，不改写原组件。带内顶层组件已采用纸面坐标。</summary>
    /// <param name="components">当前层的组件集合。</param>
    /// <param name="offsetLeft">父组件距纸面左边缘的毫米数，顶层传零。</param>
    /// <param name="offsetTop">父组件距纸面上边缘的毫米数，顶层传零。</param>
    /// <param name="token">展开每个组件前检查的取消令牌。</param>
    /// <returns>叶组件和用于分行、排序的纸面坐标。表格整体保留，交给上层按原始单元格写行。</returns>
    private static IEnumerable<(LayoutComponent Component, double Left, double Top)> ProjectCells(
        IEnumerable<LayoutComponent> components, double offsetLeft, double offsetTop, CancellationToken token)
    {
        foreach (var component in components)
        {
            token.ThrowIfCancellationRequested();
            double left = offsetLeft + component.Bounds.Left;
            double top = offsetTop + component.Bounds.Top;
            if (component.Content is ContainerLayoutContent or SubreportLayoutContent)
            {
                foreach (var leaf in ProjectCells(component.GetChildren(), left, top, token)) yield return leaf;
                continue;
            }

            // 仅终点消除十进制毫米相加产生的浮点尾差，防止同一行的 0.1 + 0.2 与 0.3 被拆开。
            yield return (component, Math.Round(left, 9), Math.Round(top, 9));
        }
    }

    /// <summary>以 RFC 2557 的 multipart/related 保存完整 HTML，所有已内嵌图片原样保留，不访问网络。</summary>
    /// <param name="html">UTF-8 HTML 字节，不把标题或报表数据插入邮件头。</param>
    /// <param name="token">每个 Base64 数据块前检查取消。</param>
    /// <returns>带内容位置与结尾边界的 MHTML 归档。</returns>
    private static byte[] Archive(byte[] html, CancellationToken token)
    {
        const string boundary = "----ArtsReport_ArchiveBoundary";
        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n" };
        writer.WriteLine("MIME-Version: 1.0");
        writer.WriteLine($"Content-Type: multipart/related; type=\"text/html\"; boundary=\"{boundary}\"");
        writer.WriteLine();
        writer.WriteLine("--" + boundary);
        writer.WriteLine("Content-Type: text/html; charset=utf-8");
        writer.WriteLine("Content-Transfer-Encoding: base64");
        writer.WriteLine("Content-Location: https://report.invalid/index.html");
        writer.WriteLine();
        for (int i = 0; i < html.Length; i += 57)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteLine(Convert.ToBase64String(html, i, Math.Min(57, html.Length - i)));
        }
        writer.WriteLine("--" + boundary + "--");
        writer.Flush();
        return stream.ToArray();
    }
}
