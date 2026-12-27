using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>生成真实ODF 1.3包及内容、样式、元数据和manifest，不产生OOXML中间文件。</summary>
internal static class OdsWorkbookWriter
{
    internal const string MediaType = "application/vnd.oasis.opendocument.spreadsheet";

    /// <summary>先完整规划和校验当前布局，再写内存ZIP；异常或取消不向调用方发布部分工作簿。</summary>
    /// <param name="context">仅属于本次渲染的准备结果和元数据。</param>
    /// <param name="token">规划、行列及部件写出合作取消。</param>
    /// <returns>原生ODS字节。</returns>
    internal static byte[] Write(RenderContext context, CancellationToken token)
    {
        var pages = context.LayoutDocument.ForOutput(context.Purpose, token).Pages;
        int count = Math.Max(1, pages.Count);
        OdsExportOptions options = context.FormatOptions as OdsExportOptions ?? new();
        OdsFrozenPane[] panes = OdsViewSettings.Snapshot(options, count, token);
        OdsStyleCatalog styles = new(); OdsImageCatalog images = new(); List<OdsWorksheet> sheets = []; List<XElement> tables = [];
        for (int index = 0; index < count; index++)
        {
            token.ThrowIfCancellationRequested();
            ReportLayoutPage? page = index < pages.Count ? pages[index] : null;
            OdsWorksheet sheet = OdsWorksheetBuilder.Build(page, styles, images, index + 1, options.AllowOverlappingTextBoxes, token);
            sheets.Add(sheet); tables.Add(OdsTableWriter.Build(sheet, styles, index + 1, token));
        }
        XElement content = Root("document-content");
        content.Add(new XElement(Office + "automatic-styles", styles.Elements),
            new XElement(Office + "body", new XElement(Office + "spreadsheet", tables)));
        XElement stylePart = PageStyles(sheets, styles.CommonElements); XElement metadata = Metadata(context);
        XElement? settings = OdsViewSettings.Build(sheets, panes, token);
        using MemoryStream memory = new();
        using (ZipArchive archive = new(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            // ODF要求mimetype为首项、STORED、无BOM/换行或extra field；MemoryStream允许回填正确大小。
            using (Stream mime = archive.CreateEntry("mimetype", CompressionLevel.NoCompression).Open())
                mime.Write(Encoding.ASCII.GetBytes(MediaType));
            token.ThrowIfCancellationRequested(); Part(archive, "content.xml", content);
            token.ThrowIfCancellationRequested(); Part(archive, "styles.xml", stylePart);
            token.ThrowIfCancellationRequested(); Part(archive, "meta.xml", metadata);
            if (settings is not null) { token.ThrowIfCancellationRequested(); Part(archive, "settings.xml", settings); }
            XElement manifest = new(Manifest + "manifest", new XAttribute(XNamespace.Xmlns + "manifest", Manifest),
                new XAttribute(Manifest + "version", "1.3"),
                new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "/"), new XAttribute(Manifest + "media-type", MediaType),
                    new XAttribute(Manifest + "version", "1.3")));
            foreach (string name in new[] { "content.xml", "styles.xml", "meta.xml" })
                manifest.Add(new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", name), new XAttribute(Manifest + "media-type", "text/xml")));
            if (settings is not null)
                manifest.Add(new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "settings.xml"), new XAttribute(Manifest + "media-type", "text/xml")));
            foreach (OdsImageResource image in images.Resources)
            {
                token.ThrowIfCancellationRequested();
                using (Stream stream = archive.CreateEntry(image.Path, CompressionLevel.Optimal).Open()) stream.Write(image.Content);
                manifest.Add(new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", image.Path), new XAttribute(Manifest + "media-type", image.Mime)));
            }
            Part(archive, "META-INF/manifest.xml", manifest);
        }
        token.ThrowIfCancellationRequested(); return memory.ToArray();
    }

    /// <summary>为每张工作表保存实际物理纸张，布局已包含留白，ODF不再重复叠加页面边距。</summary>
    /// <param name="sheets">本次实际输出表集合。</param>
    /// <param name="dataStyles">唯一目录登记的公共数据样式，跨部件提供条件目标及单元格数据格式引用。</param>
    /// <returns>ODF styles.xml文档根。</returns>
    private static XElement PageStyles(IReadOnlyList<OdsWorksheet> sheets, IEnumerable<XElement> dataStyles)
    {
        XElement root = Root("document-styles"), automatic = new(Office + "automatic-styles"), masters = new(Office + "master-styles");
        for (int index = 0; index < sheets.Count; index++)
        {
            OdsWorksheet sheet = sheets[index]; string layout = $"Layout{index + 1}";
            automatic.Add(new XElement(Style + "page-layout", new XAttribute(Style + "name", layout),
                new XElement(Style + "page-layout-properties", new XAttribute(Fo + "page-width", N(sheet.Width) + "mm"),
                    new XAttribute(Fo + "page-height", N(sheet.Height) + "mm"), new XAttribute(Fo + "margin", "0mm"),
                    new XAttribute(Style + "print-orientation", sheet.Width > sheet.Height ? "landscape" : "portrait"))));
            masters.Add(new XElement(Style + "master-page", new XAttribute(Style + "name", $"Master{index + 1}"), new XAttribute(Style + "page-layout-name", layout)));
        }
        root.Add(new XElement(Office + "styles", dataStyles), automatic, masters); return root;
    }

    /// <summary>从本次渲染上下文写入文档信息，不从业务数据或其他租户对象猜测元数据。</summary>
    /// <param name="context">正式渲染上下文。</param>
    /// <returns>ODF meta.xml根节点。</returns>
    private static XElement Metadata(RenderContext context)
    {
        XElement values = new(Office + "meta", new XElement(Meta + "generator", context.Creator ?? "ArtsReport"),
            new XElement(Dc + "title", context.Title));
        if (context.Author is not null) values.Add(new XElement(Dc + "creator", context.Author));
        if (context.Subject is not null) values.Add(new XElement(Dc + "description", context.Subject));
        if (context.Keywords is not null)
            foreach (string keyword in context.Keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                values.Add(new XElement(Meta + "keyword", keyword));
        XElement root = Root("document-meta"); root.Add(values); return root;
    }

    /// <summary>用无BOM UTF-8写入一个原生XML部件，XML写入器负责业务文字转义。</summary>
    /// <param name="archive">当前ZIP。</param>
    /// <param name="name">相对部件路径。</param>
    /// <param name="root">已经物化的规范根节点。</param>
    private static void Part(ZipArchive archive, string name, XElement root)
    {
        using Stream stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
        using XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false, Indent = false });
        new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(writer);
    }
}
