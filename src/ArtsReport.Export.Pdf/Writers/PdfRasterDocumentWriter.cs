using System.Globalization;
using System.IO.Compression;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Navigation;

namespace ArtsReport.Export.Pdf;

/// <summary>将浏览器已绘制的连续 RGBA 画布分成物理页并写入无损 PDF，不初始化本机绘图库。</summary>
public static class PdfRasterDocumentWriter
{
    /// <summary>使用原始布局收集交互域，并将授权绘制的像素按原纸张毫米尺寸嵌入文档。</summary>
    /// <param name="context">包含未经裁剪的准备结果、输出用途及可选 PDF 设置的请求。</param>
    /// <param name="rgba">调用方须按输出用途过滤后绘制的 96 DPI 直通 RGBA 画布，窄页左对齐，每页后含 12 行间隔。</param>
    /// <param name="cancellationToken">逐页和逐行检查的取消令牌。</param>
    /// <returns>含书签和交互域的完整 PDF 文件。</returns>
    /// <exception cref="ReportRenderingException">页面为空、尺寸无效、像素数量不匹配或选择了不支持的归档格式。</exception>
    public static byte[] Write(RenderContext context, byte[] rgba, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rgba);
        cancellationToken.ThrowIfCancellationRequested();
        var (layout, options) = PdfReportExporter.Prepare(context, new(), cancellationToken);
        if (layout.Pages.Count == 0) throw new ReportRenderingException("PDF 至少需要一个物理页面。");
        if (options.PdfA) throw new ReportRenderingException("浏览器位图 PDF 不支持 PDF/A，请使用本机导出器。");
        var (width, height, sizes) = PngReportExporter.MeasureRaster(layout.Pages, RenderFormat.Png, null);
        if (rgba.Length != checked(width * height * 4))
            throw new ReportRenderingException("PDF 画布像素长度与当前页面尺寸不符。");
        PdfSigningSession.ValidateOptions(options, layout.Pages.Count);
        PdfFormWriter.ValidateOptions(options, layout.Pages);
        if (options.FormFields.Any(f => f.Kind == PdfFormFieldKind.Text && !f.Value.All(char.IsAscii)))
            throw new ReportRenderingException("请使用本机导出器生成含非 ASCII 预填文字的表单域。");
        if (OperatingSystem.IsBrowser() && (!string.IsNullOrEmpty(options.UserPassword) || !string.IsNullOrEmpty(options.OwnerPassword)))
            throw new ReportRenderingException("请使用本机导出器生成密码加密的 PDF。");

        Dictionary<int, byte[]> objects = new()
        {
            [1] = "<< /Type /Catalog /Pages 2 0 R >>"u8.ToArray(),
            [3] = Metadata(context, options)
        };
        var kids = new StringBuilder();
        int top = 0;
        for (int i = 0; i < layout.Pages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = layout.Pages[i];
            if (page.Width <= 0 || page.Height <= 0) throw new ReportRenderingException("PDF 页面宽高必须为正数。");
            string w = Points(page.Width), h = Points(page.Height);
            int id = PageId(i);
            kids.Append($"{id} 0 R ");
            objects[id] = Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Resources << /XObject << /Im {id + 1} 0 R >> >> /Contents {id + 2} 0 R >>");
            int pw = sizes[2 * i], ph = sizes[2 * i + 1];
            // 画布按整像素向上取整，嵌入后再缩放回毫米纸张。按实际缩放比留白，不让边缘回移到起印线上方。
            int start = page.ContinuationTop is double cut ? (int)Math.Ceiling(cut / page.Height * ph) : 0;
            objects[id + 1] = Image(rgba, width, top, pw, ph, start, cancellationToken);
            string commands = $"q {w} 0 0 {h} 0 0 cm /Im Do Q";
            objects[id + 2] = Encoding.ASCII.GetBytes($"<< /Length {commands.Length} >>\nstream\n{commands}\nendstream");
            top += ph + PngReportExporter.DisplayGap;
        }
        objects[2] = Encoding.ASCII.GetBytes($"<< /Type /Pages /Count {layout.Pages.Count} /Kids [{kids}] >>");
        AddLinks(objects, layout, cancellationToken);
        return PdfPostProcessor.WriteObjects(objects, 1, 3, layout, options, cancellationToken);
    }

    /// <summary>前三个对象为目录、页面树和元数据，其后每页依次分配页面、图像和绘制流。</summary>
    private static int PageId(int index) => 4 + index * 3;

    /// <summary>毫米转换为 PDF 磅，避免将整像素尺寸反推成纸张大小。</summary>
    private static string Points(double mm) => LayoutUnitConverter.MillimetersToPoints(mm).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>先记录整份文档中的第一个同名书签，再按物理页顺序附加已裁剪的链接注释，保留向后跳转能力。</summary>
    private static void AddLinks(Dictionary<int, byte[]> objects, ReportLayoutDocument layout, CancellationToken token)
    {
        Dictionary<string, string> bookmarks = new(StringComparer.Ordinal);
        List<(int Page, string Rectangle, LayoutComponent Component)> links = [];
        for (int i = 0; i < layout.Pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var band in layout.Pages[i].Bands)
                foreach (var component in band.Components) Visit(component, i, 0, 0);
        }
        int id = PageId(layout.Pages.Count);
        foreach (var group in links.GroupBy(x => x.Page))
        {
            StringBuilder references = new();
            foreach (var item in group)
            {
                token.ThrowIfCancellationRequested();
                var component = item.Component;
                string? value = component.HyperlinkValue?.Trim();
                string? action = component.HyperlinkKind switch
                {
                    ReportHyperlinkKind.Url when ReportLinkTarget.ResolveUrl(component.HyperlinkValue) is { } url
                        => $"/A << /S /URI /URI <{Convert.ToHexString(Encoding.UTF8.GetBytes(url))}> >>",
                    ReportHyperlinkKind.PageNumber when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)
                        && p > 0 && p <= layout.Pages.Count => $"/Dest [{PageId(p - 1)} 0 R /Fit]",
                    ReportHyperlinkKind.Bookmark when value != null && bookmarks.TryGetValue(value, out var dest) => dest,
                    _ => null,
                };
                if (action is null) continue;
                objects[id] = Encoding.ASCII.GetBytes($"<< /Type /Annot /Subtype /Link /Rect [{item.Rectangle}] /Border [0 0 0] {action} >>");
                references.Append($"{id++} 0 R ");
            }
            if (references.Length > 0) PdfWidgetWriter.AttachWidgets(objects, PageId(group.Key), references.ToString());
        }

        void Visit(LayoutComponent component, int index, double left, double top)
        {
            token.ThrowIfCancellationRequested();
            var page = layout.Pages[index];
            var b = component.Bounds;
            left += b.Left;
            top += b.Top;
            if (!double.IsFinite(left) || !double.IsFinite(top)) return;
            if (component.Bookmark?.Trim() is { Length: > 0 } name)
                bookmarks.TryAdd(name, $"/Dest [{PageId(index)} 0 R /XYZ {Points(Math.Clamp(left, 0, page.Width))} {Points(Math.Clamp(page.Height - top, 0, page.Height))} null]");
            if (component.HyperlinkKind != ReportHyperlinkKind.None && double.IsFinite(b.Width) && double.IsFinite(b.Height))
            {
                double x = Math.Max(0, left), y = Math.Max(page.ContinuationTop ?? 0, top);
                double right = Math.Min(page.Width, left + b.Width), bottom = Math.Min(page.Height, top + b.Height);
                if (x < right && y < bottom)
                    links.Add((index, $"{Points(x)} {Points(page.Height - bottom)} {Points(right)} {Points(page.Height - y)}", component));
            }
            foreach (var child in component.GetChildren()) Visit(child, index, left, top);
        }
    }

    /// <summary>按行剔除右侧空白并将透明像素合成到白纸，用 Flate 无损压缩，长度只计压缩数据。</summary>
    private static byte[] Image(byte[] rgba, int stride, int top, int width, int height, int firstVisibleRow, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        buffer.Write(Encoding.ASCII.GetBytes($"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length "));
        long offset = buffer.Position;
        buffer.Write("           >>\nstream\n"u8);
        long start = buffer.Position;
        var row = new byte[width * 3];
        using (var zip = new ZLibStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                if (y < firstVisibleRow)
                {
                    if (y == 0) Array.Fill(row, byte.MaxValue);
                    zip.Write(row);
                    continue;
                }
                int src = 4 * (top + y) * stride;
                for (int dst = 0; dst < row.Length; dst += 3, src += 4)
                {
                    byte alpha = rgba[src + 3];
                    row[dst] = OnWhite(rgba[src], alpha);
                    row[dst + 1] = OnWhite(rgba[src + 1], alpha);
                    row[dst + 2] = OnWhite(rgba[src + 2], alpha);
                }
                zip.Write(row);
            }
        }
        string length = (buffer.Position - start).ToString(CultureInfo.InvariantCulture);
        buffer.Write("\nendstream"u8);
        buffer.Position = offset;
        buffer.Write(Encoding.ASCII.GetBytes(length));
        return buffer.ToArray();
    }

    /// <summary>按直通透明度合成单个颜色通道，保留原始不透明像素。</summary>
    private static byte OnWhite(byte value, byte alpha) => alpha == 255 ? value : (byte)(255 - ((255 - value) * alpha + 127) / 255);

    /// <summary>文档属性统一使用 UTF-16 大端十六进制，属性内容不能改变 PDF 对象语法。</summary>
    private static byte[] Metadata(RenderContext context, PdfExportOptions options)
    {
        var text = new StringBuilder("<<");
        Add("Title", context.Title);
        Add("Author", context.Author);
        Add("Subject", context.Subject);
        Add("Keywords", context.Keywords);
        Add("Creator", context.Creator);
        Add("Producer", options.Producer);
        Add("CreationDate", options.Creation?.ToUniversalTime().ToString("'D:'yyyyMMddHHmmss'Z'", CultureInfo.InvariantCulture));
        Add("ModDate", options.Modified?.ToUniversalTime().ToString("'D:'yyyyMMddHHmmss'Z'", CultureInfo.InvariantCulture));
        return Encoding.ASCII.GetBytes(text.Append(" >>").ToString());

        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) text.Append($" /{key} {PdfPostProcessor.EncodePdfUtf16BeHex(value)}");
        }
    }
}
