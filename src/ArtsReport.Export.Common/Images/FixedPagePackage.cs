using System.IO.Compression;
using System.Text;
using System.Xml;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>把全彩纸面封装成 XPS 固定页或包含内嵌 TIFF 的 PPML 作业，资源和定位不依赖宿主路径。</summary>
internal static class FixedPagePackage
{
    /// <summary>生成 XPS 1.0 的 OPC 根关系、固定文档序列、固定文档和每页的必需图像资源。</summary>
    /// <param name="papers">按页序排列的纸面，尺寸以 96 DPI 像素表示。</param>
    /// <param name="token">逐页及编码像素时检查取消。</param>
    /// <returns>自包含的 XPS 文件。</returns>
    internal static byte[] Xps(IReadOnlyList<RasterPaper> papers, CancellationToken token)
    {
        const string xps = "http://schemas.microsoft.com/xps/2005/06";
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            Part(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="fdseq" ContentType="application/vnd.ms-package.xps-fixeddocumentsequence+xml"/>
                  <Default Extension="fdoc" ContentType="application/vnd.ms-package.xps-fixeddocument+xml"/>
                  <Default Extension="fpage" ContentType="application/vnd.ms-package.xps-fixedpage+xml"/>
                  <Default Extension="tif" ContentType="image/tiff"/>
                </Types>
                """);
            Part(zip, "_rels/.rels", Relationship("fixedrepresentation", "/Report.fdseq"));
            Part(zip, "Report.fdseq", $"<FixedDocumentSequence xmlns=\"{xps}\"><DocumentReference Source=\"/Report.fdoc\"/></FixedDocumentSequence>");
            var document = new StringBuilder($"<FixedDocument xmlns=\"{xps}\">");
            for (int index = 0; index < papers.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var paper = papers[index];
                string page = FormattableString.Invariant($"Pages/{index + 1}.fpage");
                string image = FormattableString.Invariant($"Images/{index + 1}.tif");
                document.Append($"<PageContent Source=\"/{page}\"/>");
                Part(zip, page, FormattableString.Invariant($"""
                    <FixedPage xmlns="{xps}" xml:lang="zh-CN" Width="{paper.Width}" Height="{paper.Height}">
                      <Path Data="M0,0 L{paper.Width},0 {paper.Width},{paper.Height} 0,{paper.Height} Z">
                        <Path.Fill><ImageBrush ImageSource="/{image}" Viewbox="0,0,{paper.Width},{paper.Height}" Viewport="0,0,{paper.Width},{paper.Height}" ViewboxUnits="Absolute" ViewportUnits="Absolute"/></Path.Fill>
                      </Path>
                    </FixedPage>
                    """));
                Part(zip, "Pages/_rels/" + Path.GetFileName(page) + ".rels", Relationship("required-resource", "/" + image));
                using var imageStream = zip.CreateEntry(image, CompressionLevel.Fastest).Open();
                imageStream.Write(Tiff(paper, token));
            }
            Part(zip, "Report.fdoc", document.Append("</FixedDocument>").ToString());
        }
        return stream.ToArray();
    }

    /// <summary>写入独立的 PPML 2.1 文档集合，各页使用独立的文档尺寸并保留内部二进制对象。</summary>
    /// <param name="papers">按物理页序排列的画布区域。</param>
    /// <param name="token">逐页和像素写入期间检查取消。</param>
    /// <returns>包含 Base64 资源的 UTF-8 PPML，无外部依赖。</returns>
    internal static byte[] Ppml(IReadOnlyList<RasterPaper> papers, CancellationToken token)
    {
        const string ns = "http://www.podi.org/ppml/ppml210.xsd";
        using var stream = new MemoryStream(PpmlCapacity(papers, token));
        using var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        w.WriteStartElement("PPML", ns);
        w.WriteAttributeString("Creator", "ArtsReport");
        w.WriteStartElement("DOCUMENT_SET", ns);
        foreach (var paper in papers)
        {
            token.ThrowIfCancellationRequested();
            string dimensions = FormattableString.Invariant($"{paper.Width * 0.75:0.##} {paper.Height * 0.75:0.##}");
            w.WriteStartElement("DOCUMENT", ns);
            w.WriteAttributeString("Dimensions", dimensions);
            w.WriteStartElement("PAGE", ns);
            w.WriteStartElement("MARK", ns);
            w.WriteAttributeString("Position", "0 0");
            w.WriteElementString("VIEW", ns, "");
            w.WriteStartElement("OBJECT", ns);
            w.WriteAttributeString("Position", "0 0");
            w.WriteStartElement("SOURCE", ns);
            w.WriteAttributeString("Format", "image/tiff");
            w.WriteAttributeString("Dimensions", dimensions);
            w.WriteStartElement("INTERNAL_DATA", ns);
            w.WriteAttributeString("Encoding", "Base64");
            var image = Tiff(paper, token);
            w.WriteBase64(image, 0, image.Length);
            w.WriteEndElement(); // INTERNAL_DATA
            w.WriteEndElement(); // SOURCE
            w.WriteElementString("VIEW", ns, "");
            w.WriteEndElement(); // OBJECT
            w.WriteEndElement(); // MARK
            w.WriteEndElement(); // PAGE
            w.WriteEndElement(); // DOCUMENT
        }
        w.WriteEndDocument();
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>在生成任何 TIFF 前累计核对 Base64 膨胀后文件的字节数。文件头和各页标记均按固定上界预留。</summary>
    /// <param name="papers">已通过统一绘制像素检查的页面。</param>
    /// <param name="token">逐页检查取消。</param>
    /// <returns>供 XML 流一次性预留的文件字节数。</returns>
    /// <exception cref="ReportRenderingException">预计输出超过 256 MiB。</exception>
    private static int PpmlCapacity(IReadOnlyList<RasterPaper> papers, CancellationToken token)
    {
        long bytes = 256;
        foreach (var page in papers)
        {
            token.ThrowIfCancellationRequested();
            // 单帧 TIFF 的头、目录、分辨率及末尾补齐共至多 229 字节，保留 256 字节。
            long image = 256 + 3L * page.Width * page.Height;
            bytes += 512 + (image + 2) / 3 * 4;
            if (bytes > PrintStreamWriter.OutputByteLimit)
                throw new ReportRenderingException("PPML 预计输出超过 256 MiB，请减少页面或分批导出。");
        }
        return (int)bytes;
    }

    /// <summary>复用多页编码器，以一张纸为一个资源，纸张原点为左上角。</summary>
    /// <param name="page">纸面区域。</param>
    /// <param name="token">写行时检查取消。</param>
    /// <returns>单帧 RGB TIFF。</returns>
    private static byte[] Tiff(RasterPaper page, CancellationToken token) =>
        TiffImageEncoder.Encode([(page.Width, page.Height, page.ReadRow)], page.Rgba, token);

    /// <summary>为一个内部固定路径写入 XPS 资源关系，不接受模板路径。</summary>
    /// <param name="type">固定关系名称。</param>
    /// <param name="target">根相对部件地址。</param>
    /// <returns>一个 OPC 关系部件的 XML。</returns>
    private static string Relationship(string type, string target) =>
        $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"http://schemas.microsoft.com/xps/2005/06/{type}\" Target=\"{target}\"/></Relationships>";

    /// <summary>写入一个 UTF-8 标记部件并关闭条目，允许下一部件立即开始写入。</summary>
    /// <param name="package">本次输出的 OPC 容器。</param>
    /// <param name="name">容器内路径。</param>
    /// <param name="content">不含用户提供的 XML 片段的固定标记。</param>
    private static void Part(ZipArchive package, string name, string content)
    {
        using var stream = package.CreateEntry(name).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
