using System.Buffers.Binary;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace ArtsReport.Export.Word.Import;

/// <summary>只读取受限的普通 DOCX，遍历全包检查外部关系与活动内容，不解析外部资源或解压到磁盘。</summary>
internal static class DocxPackageReader
{
    /// <summary>当前支持的过渡版 WordprocessingML 命名空间。</summary>
    internal static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string MainPath = "word/document.xml";
    private const string MainType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    private const string OfficeDocument = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const int MiB = 1024 * 1024;

    /// <summary>检查中央目录、各部件解压上限和 XML，再返回唯一受支持的正文。</summary>
    /// <param name="content">完整 DOCX 包。</param>
    /// <param name="token">调用方取消令牌。</param>
    /// <returns>主文档的正文节点。</returns>
    internal static XElement ReadBody(ReadOnlyMemory<byte> content, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (content.Length is < 22 or > 16 * MiB) throw new InvalidDataException("DOCX 文件为空、过短或超过 16 MiB。");
        var bytes = content.Span;
        int end = bytes.LastIndexOf("PK\u0005\u0006"u8);
        if (!bytes.StartsWith("PK\u0003\u0004"u8) || end < 0 || end + 22 > bytes.Length
            || BinaryPrimitives.ReadUInt16LittleEndian(bytes[(end + 10)..]) > 512
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[(end + 12)..]) > MiB)
            throw new InvalidDataException("DOCX 不是受支持的 ZIP 包或中央目录超限。");

        using var archive = new ZipArchive(new MemoryStream(content.ToArray(), writable: false), ZipArchiveMode.Read);
        if (archive.Entries.Count > 512) throw new InvalidDataException("DOCX 部件数量超过 512。");
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        XElement? main = null;
        bool typed = false, linked = false;
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            string path = entry.FullName;
            if (!names.Add(path) || path.Length is 0 or > 512 || path.IndexOfAny(['\\', ':', '%', '?', '#']) >= 0
                || path.TrimEnd('/').Split('/').Any(p => p is "" or "." or "..") || path.Any(char.IsControl))
                throw new InvalidDataException("DOCX 包含重复或非法的部件路径。");
            if (path.EndsWith('/') && entry.Length == 0) continue;
            if (entry.Length < 0 || entry.Length > 16 * MiB || (total += entry.Length) > 64 * MiB)
                throw new InvalidDataException("DOCX 单部件或全包解压大小超限。");
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".xml" or ".rels" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff")
                || path.Contains("activeX/", StringComparison.OrdinalIgnoreCase)
                || path.Contains("embeddings/", StringComparison.OrdinalIgnoreCase)
                || path.Contains("customUI/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("DOCX 包含活动内容、嵌入对象或未允许的部件类型。");
            if (extension is not (".xml" or ".rels")) continue;
            if (entry.Length > 8 * MiB || (extension == ".rels" || path == "[Content_Types].xml") && entry.Length > MiB)
                throw new InvalidDataException("DOCX XML 或关系部件过大。");
            var root = ReadXml(entry, token);
            if (path == "[Content_Types].xml") { CheckTypes(root); typed = true; }
            else if (extension == ".rels")
            {
                bool isRoot = path == "_rels/.rels";
                CheckRelationships(root, path, isRoot);
                if (isRoot) linked = true;
            }
            else if (path == MainPath) main = root;
        }
        if (!typed || !linked || main?.Name != W + "document" || main.Elements(W + "body").Take(2).Count() != 1)
            throw new InvalidDataException("DOCX 缺少主文档声明、包入口或唯一的 Word 正文。");
        return main.Element(W + "body")!;
    }

    /// <summary>实际读取长度必须和已校验的声明相同，禁用 DTD 及解析器，限深限节点后再物化 XML。</summary>
    /// <param name="entry">已确认上限的 XML 部件。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>已检查过结构的 XML 根元素。</returns>
    private static XElement ReadXml(ZipArchiveEntry entry, CancellationToken token)
    {
        byte[] buffer = new byte[(int)entry.Length];
        using var input = entry.Open();
        input.ReadExactly(buffer);
        if (input.ReadByte() != -1) throw new InvalidDataException("DOCX 部件实际长度与声明不符。");
        using var source = new MemoryStream(buffer, writable: false);
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 * MiB,
            MaxCharactersFromEntities = 1024, IgnoreComments = true,
        };
        using (var reader = XmlReader.Create(source, settings))
        {
            int count = 0;
            while (reader.Read())
            {
                if ((++count & 255) == 0) token.ThrowIfCancellationRequested();
                if (reader.Depth > 64 || reader.AttributeCount > 128 || count > 200_000)
                    throw new InvalidDataException("DOCX XML 部件的嵌套深度、属性或节点数量超限。");
                if (reader.NodeType == XmlNodeType.ProcessingInstruction
                    || reader.NodeType == XmlNodeType.Element && reader.LocalName is "altChunk" or "object" or "OLEObject"
                        or "control" or "fldChar" or "fldSimple" or "instrText" or "delInstrText" or "script" or "subDoc" or "attachedTemplate")
                    throw new InvalidDataException("DOCX 不允许活动对象、域代码或外部文档。");
            }
        }
        source.Position = 0;
        using var checkedReader = XmlReader.Create(source, settings);
        return XElement.Load(checkedReader, LoadOptions.PreserveWhitespace);
    }

    /// <summary>只接受一个普通 Word 主文档类型，拒绝宏、活动组件和嵌入包。</summary>
    /// <param name="root">内容类型清单。</param>
    private static void CheckTypes(XElement root)
    {
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        if (root.Name != ct + "Types") throw new InvalidDataException("DOCX 内容类型清单无效。");
        int found = 0;
        foreach (var item in root.Elements())
        {
            string type = (string?)item.Attribute("ContentType") ?? "";
            if (item.Name != ct + "Default" && item.Name != ct + "Override" || type.Length == 0
                || type.Contains("macro", StringComparison.OrdinalIgnoreCase) || type.Contains("vba", StringComparison.OrdinalIgnoreCase)
                || type.Contains("activex", StringComparison.OrdinalIgnoreCase) || type.Contains("oleobject", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("DOCX 包含不支持的活动内容类型。");
            if ((string?)item.Attribute("PartName") == "/" + MainPath)
            {
                if (item.Name != ct + "Override" || type != MainType) throw new InvalidDataException("只接受普通 DOCX 主文档。");
                found++;
            }
        }
        if (found != 1) throw new InvalidDataException("DOCX 主文档内容类型声明缺失或重复。");
    }

    /// <summary>检查所有关系的目标及类型，不跟随 URI，允许从 Word 子目录回到包内根目录。</summary>
    /// <param name="root">关系文件。</param>
    /// <param name="path">包内关系部件路径。</param>
    /// <param name="isRoot">是否为包入口。</param>
    private static void CheckRelationships(XElement root, string path, bool isRoot)
    {
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        if (root.Name != rel + "Relationships") throw new InvalidDataException("DOCX 关系文件格式无效。");
        int mainCount = 0;
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (var item in root.Elements())
        {
            string target = (string?)item.Attribute("Target") ?? "";
            string type = (string?)item.Attribute("Type") ?? "";
            string id = (string?)item.Attribute("Id") ?? "";
            if (item.Name != rel + "Relationship" || id.Length == 0 || !ids.Add(id) || type.Length == 0
                || (string?)item.Attribute("TargetMode") is not (null or "Internal")
                || target.Length is 0 or > 512 || target.StartsWith("//", StringComparison.Ordinal)
                || target.IndexOfAny(['\\', ':', '%', '?', '#']) >= 0 || target.Any(char.IsControl)
                || type.Split('/')[^1].ToLowerInvariant() is "oleobject" or "control" or "vbaproject" or "attachedtemplate"
                    or "afchunk" or "package" or "subdocument" or "activexcontrolbinary")
                throw new InvalidDataException("DOCX 包含外部链接、活动内容或无效的部件关系。");
            int depth = target.StartsWith('/') ? 0 : Math.Max(0, path.Count(c => c == '/') - 1);
            foreach (string part in target.Split('/'))
            {
                if (part == "..") depth--;
                else if (part is not ("" or ".")) depth++;
                if (depth < 0) throw new InvalidDataException("DOCX 关系目标越出包根目录。");
            }
            if (isRoot && type == OfficeDocument)
            {
                if (target.TrimStart('/') != MainPath) throw new InvalidDataException("仅支持标准位置的 DOCX 主文档。");
                mainCount++;
            }
        }
        if (isRoot && mainCount != 1) throw new InvalidDataException("DOCX 包入口缺少唯一主文档。");
    }
}
