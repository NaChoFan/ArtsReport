using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Layout;

namespace ArtsReport.Export.Pdf;

/// <summary>
/// 对 SkiaSharp 生成的原生 PDF 执行标准后处理：注入原生书签大纲（/Outlines）与 ISO 32000-1 V2/R3 128 位 RC4 权限加密。
/// </summary>
internal static partial class PdfPostProcessor
{
    private static readonly byte[] PasswordPadding =
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41,
        0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80,
        0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    ];

    /// <summary>
    /// 按需为 PDF 注入书签、密码加密或分离式签名，均未启用时零拷贝返回原字节。
    /// </summary>
    internal static byte[] Process(byte[] pdfBytes, ReportLayoutDocument layout, PdfExportOptions options, CancellationToken cancellationToken)
    {
        bool needsOutlines = options.IncludeOutlines && layout.Outlines.Count > 0;
        bool needsEncryption = !string.IsNullOrEmpty(options.UserPassword) || !string.IsNullOrEmpty(options.OwnerPassword);
        if (!needsOutlines && !needsEncryption && options.Signature is null && options.FormFields.Count == 0) return pdfBytes;

        cancellationToken.ThrowIfCancellationRequested();
        PdfSigningSession.ValidateOptions(options, layout.Pages.Count);
        PdfFormWriter.ValidateOptions(options, layout.Pages);
        return Finish(ParsePdf(pdfBytes), layout, options, cancellationToken);
    }

    /// <summary>直接序列化托管绘制的对象表，不重新扫描可能含有任意二进制像素的图像流。</summary>
    /// <param name="objects">已分配对象编号的完整页面树。</param>
    /// <param name="rootId">文档目录对象编号。</param>
    /// <param name="infoId">文档信息对象编号。</param>
    /// <param name="layout">已过滤的实际页面。</param>
    /// <param name="options">已校验的当前文档设置。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>包含书签和交互域的完整文档。</returns>
    internal static byte[] WriteObjects(Dictionary<int, byte[]> objects, int rootId, int infoId, ReportLayoutDocument layout,
        PdfExportOptions options, CancellationToken token) => Finish(new ParsedPdf(objects, rootId, infoId), layout, options, token);

    private static byte[] Finish(ParsedPdf parsed, ReportLayoutDocument layout, PdfExportOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (options.IncludeOutlines && layout.Outlines.Count > 0)
        {
            InjectOutlines(parsed, layout);
        }

        if (!string.IsNullOrEmpty(options.UserPassword) || !string.IsNullOrEmpty(options.OwnerPassword))
        {
            return WriteEncryptedPdf(parsed, options, cancellationToken);
        }

        if (options.Signature is not null || options.FormFields.Count != 0)
        {
            string root = Encoding.Latin1.GetString(parsed.Objects[parsed.RootId]);
            var pages = ResolvePageObjectIds(parsed, root);
            if (pages.Count != layout.Pages.Count) throw new InvalidOperationException("PDF 交互域无法确认完整页面树。");
            if (options.Signature is not { } signature)
            {
                new PdfFormWriter(parsed.Objects).Write(options.FormFields, parsed.RootId, pages, layout.Pages, cancellationToken);
                return WritePlainPdf(parsed);
            }
            var session = new PdfSigningSession(signature, parsed.Objects, parsed.RootId, pages[0]);
            byte[] document = SerializePdf(parsed.Objects, parsed.RootId, parsed.InfoId, null, null, session);
            return session.Sign(document, cancellationToken);
        }

        return WritePlainPdf(parsed);
    }

    private static ParsedPdf ParsePdf(byte[] pdfBytes)
    {
        string latin1 = Encoding.Latin1.GetString(pdfBytes);
        int startXrefPos = latin1.LastIndexOf("startxref", StringComparison.Ordinal);
        if (startXrefPos < 0) throw new InvalidOperationException("无法定位 PDF startxref。");

        int trailerPos = latin1.LastIndexOf("trailer", startXrefPos, StringComparison.Ordinal);
        if (trailerPos < 0) throw new InvalidOperationException("无法定位 PDF trailer。");

        string trailerText = latin1[trailerPos..startXrefPos];
        Match rootMatch = RootRefRegex().Match(trailerText);
        if (!rootMatch.Success) throw new InvalidOperationException("PDF trailer 缺少 /Root 引用。");
        int rootId = int.Parse(rootMatch.Groups[1].Value, CultureInfo.InvariantCulture);

        int? infoId = null;
        Match infoMatch = InfoRefRegex().Match(trailerText);
        if (infoMatch.Success) infoId = int.Parse(infoMatch.Groups[1].Value, CultureInfo.InvariantCulture);

        Dictionary<int, byte[]> objects = [];
        MatchCollection objMatches = ObjHeaderRegex().Matches(latin1);
        for (int i = 0; i < objMatches.Count; i++)
        {
            Match m = objMatches[i];
            if (m.Index >= trailerPos) break;
            int id = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int bodyStart = m.Index + m.Length;
            int searchEnd = i + 1 < objMatches.Count ? objMatches[i + 1].Index : trailerPos;
            int endObjIdx = latin1.LastIndexOf("endobj", searchEnd, searchEnd - bodyStart, StringComparison.Ordinal);
            if (endObjIdx < bodyStart) continue;

            // 去除首尾换行保留精确对象字节（含二进制 stream 原始内容）。
            while (bodyStart < endObjIdx && pdfBytes[bodyStart] is (byte)'\r' or (byte)'\n') bodyStart++;
            int bodyEnd = endObjIdx;
            while (bodyEnd > bodyStart && pdfBytes[bodyEnd - 1] is (byte)'\r' or (byte)'\n') bodyEnd--;

            byte[] body = new byte[bodyEnd - bodyStart];
            Buffer.BlockCopy(pdfBytes, bodyStart, body, 0, body.Length);
            objects[id] = body;
        }

        return new ParsedPdf(objects, rootId, infoId);
    }

    private static void InjectOutlines(ParsedPdf parsed, ReportLayoutDocument layout)
    {
        if (!parsed.Objects.TryGetValue(parsed.RootId, out byte[]? rootBytes)) return;
        string rootText = Encoding.Latin1.GetString(rootBytes);
        List<int> pageObjIds = ResolvePageObjectIds(parsed, rootText);
        if (pageObjIds.Count == 0) return;

        int nextId = parsed.Objects.Keys.DefaultIfEmpty(0).Max() + 1;
        int outlinesRootId = nextId++;

        List<OutlineEntry> flat = [];
        BuildOutlineEntries(layout.Outlines, outlinesRootId, ref nextId, flat);
        if (flat.Count == 0) return;

        List<OutlineEntry> topLevel = flat.Where(e => e.ParentId == outlinesRootId).ToList();
        int totalCount = flat.Count;
        string rootDict = $"<< /Type /Outlines /First {topLevel[0].ObjId} 0 R /Last {topLevel[^1].ObjId} 0 R /Count {totalCount} >>";
        parsed.Objects[outlinesRootId] = Encoding.Latin1.GetBytes(rootDict);

        foreach (OutlineEntry entry in flat)
        {
            int pageIdx = Math.Clamp(entry.Node.PageNumber - 1, 0, pageObjIds.Count - 1);
            int pageObjId = pageObjIds[pageIdx];
            double pageHeightPt = (layout.Pages[pageIdx].Height > 0 ? layout.Pages[pageIdx].Height : 297.0) * 72.0 / 25.4;
            double topPt = Math.Max(0, pageHeightPt - (entry.Node.Top * 72.0 / 25.4));

            StringBuilder sb = new();
            sb.Append("<< /Title ");
            sb.Append(EncodePdfUtf16BeHex(entry.Node.Text));
            sb.Append($" /Parent {entry.ParentId} 0 R");
            if (entry.PrevId.HasValue) sb.Append($" /Prev {entry.PrevId.Value} 0 R");
            if (entry.NextId.HasValue) sb.Append($" /Next {entry.NextId.Value} 0 R");
            if (entry.FirstChildId.HasValue) sb.Append($" /First {entry.FirstChildId.Value} 0 R /Last {entry.LastChildId!.Value} 0 R /Count {entry.DescendantCount}");
            sb.Append($" /Dest [{pageObjId} 0 R /XYZ 0 {topPt.ToString("0.##", CultureInfo.InvariantCulture)} null] >>");
            parsed.Objects[entry.ObjId] = Encoding.Latin1.GetBytes(sb.ToString());
        }

        int closeIdx = rootText.LastIndexOf(">>", StringComparison.Ordinal);
        if (closeIdx >= 0)
        {
            string updatedRoot = rootText[..closeIdx] + $" /Outlines {outlinesRootId} 0 R /PageMode /UseOutlines >>";
            parsed.Objects[parsed.RootId] = Encoding.Latin1.GetBytes(updatedRoot);
        }
    }

    private static int BuildOutlineEntries(IReadOnlyList<LayoutOutlineNode> nodes, int parentId, ref int nextId, List<OutlineEntry> flat)
    {
        List<OutlineEntry> siblings = [];
        int totalAdded = 0;
        foreach (LayoutOutlineNode node in nodes)
        {
            OutlineEntry entry = new(nextId++, parentId, node);
            siblings.Add(entry);
            flat.Add(entry);
            totalAdded++;
            if (node.Children.Count > 0)
            {
                int childStart = flat.Count;
                int childTotal = BuildOutlineEntries(node.Children, entry.ObjId, ref nextId, flat);
                List<OutlineEntry> directChildren = flat.Skip(childStart).Where(c => c.ParentId == entry.ObjId).ToList();
                if (directChildren.Count > 0)
                {
                    entry.FirstChildId = directChildren[0].ObjId;
                    entry.LastChildId = directChildren[^1].ObjId;
                    entry.DescendantCount = childTotal;
                }
                totalAdded += childTotal;
            }
        }

        for (int i = 0; i < siblings.Count; i++)
        {
            if (i > 0) siblings[i].PrevId = siblings[i - 1].ObjId;
            if (i + 1 < siblings.Count) siblings[i].NextId = siblings[i + 1].ObjId;
        }

        return totalAdded;
    }

    private static List<int> ResolvePageObjectIds(ParsedPdf parsed, string rootText)
    {
        List<int> pages = [];
        Match pagesRef = PagesRefRegex().Match(rootText);
        if (!pagesRef.Success) return pages;

        int pagesId = int.Parse(pagesRef.Groups[1].Value, CultureInfo.InvariantCulture);
        CollectKids(parsed, pagesId, pages, new HashSet<int>());
        return pages;
    }

    private static void CollectKids(ParsedPdf parsed, int nodeId, List<int> pages, HashSet<int> visited)
    {
        if (!visited.Add(nodeId) || !parsed.Objects.TryGetValue(nodeId, out byte[]? bytes)) return;
        string text = Encoding.Latin1.GetString(bytes);
        if (text.Contains("/Type /Page", StringComparison.Ordinal) && !text.Contains("/Type /Pages", StringComparison.Ordinal))
        {
            pages.Add(nodeId);
            return;
        }

        Match kidsMatch = KidsArrayRegex().Match(text);
        if (!kidsMatch.Success) return;
        foreach (Match m in ObjRefRegex().Matches(kidsMatch.Groups[1].Value))
        {
            int childId = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            CollectKids(parsed, childId, pages, visited);
        }
    }

    private static byte[] WritePlainPdf(ParsedPdf parsed)
    {
        return SerializePdf(parsed.Objects, parsed.RootId, parsed.InfoId, encryptId: null, fileId: null);
    }

    private static byte[] WriteEncryptedPdf(ParsedPdf parsed, PdfExportOptions options, CancellationToken cancellationToken)
    {
        byte[] fileId = MD5.HashData(Encoding.UTF8.GetBytes($"ArtsReport-{parsed.Objects.Count}-{options.Producer}-{options.Creation?.Ticks ?? 0}"));
        int permFlags = BuildPermissionFlags(options.Permissions);

        string userPwd = options.UserPassword ?? string.Empty;
        string ownerPwd = string.IsNullOrEmpty(options.OwnerPassword) ? userPwd : options.OwnerPassword!;

        byte[] ownerEntry = ComputeOwnerEntry(ownerPwd, userPwd);
        byte[] encryptionKey = ComputeFileEncryptionKey(userPwd, ownerEntry, permFlags, fileId);
        byte[] userEntry = ComputeUserEntry(encryptionKey, fileId);

        Dictionary<int, byte[]> encryptedObjects = new(parsed.Objects.Count + 1);
        foreach (KeyValuePair<int, byte[]> pair in parsed.Objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] objKey = ComputeObjectKey(encryptionKey, pair.Key, 0);
            encryptedObjects[pair.Key] = EncryptPdfObject(pair.Value, objKey);
        }

        int encryptId = parsed.Objects.Keys.DefaultIfEmpty(0).Max() + 1;
        string encryptDict = $"<< /Filter /Standard /V 2 /R 3 /Length 128 /P {permFlags} /O <{Convert.ToHexString(ownerEntry)}> /U <{Convert.ToHexString(userEntry)}> >>";
        encryptedObjects[encryptId] = Encoding.Latin1.GetBytes(encryptDict);

        return SerializePdf(encryptedObjects, parsed.RootId, parsed.InfoId, encryptId, fileId);
    }

    private static byte[] SerializePdf(Dictionary<int, byte[]> objects, int rootId, int? infoId, int? encryptId, byte[]? fileId,
        PdfSigningSession? signature = null)
    {
        int maxId = objects.Keys.DefaultIfEmpty(0).Max();
        using MemoryStream ms = new();
        WriteAscii(ms, signature is null ? "%PDF-1.4\n%\xE2\xE3\xCF\xD3\n" : "%PDF-1.7\n%\xE2\xE3\xCF\xD3\n");

        long[] offsets = new long[maxId + 1];
        for (int id = 1; id <= maxId; id++)
        {
            if (!objects.TryGetValue(id, out byte[]? body)) continue;
            offsets[id] = ms.Position;
            WriteAscii(ms, $"{id} 0 obj\n");
            if (signature?.ObjectId == id) signature.BodyOffset = checked((int)ms.Position);
            ms.Write(body, 0, body.Length);
            WriteAscii(ms, "\nendobj\n");
        }

        long xrefOffset = ms.Position;
        WriteAscii(ms, $"xref\n0 {maxId + 1}\n0000000000 65535 f \n");
        for (int id = 1; id <= maxId; id++)
        {
            if (offsets[id] > 0)
            {
                WriteAscii(ms, $"{offsets[id]:D10} 00000 n \n");
            }
            else
            {
                WriteAscii(ms, "0000000000 65535 f \n");
            }
        }

        StringBuilder trailer = new();
        trailer.Append($"trailer\n<< /Size {maxId + 1} /Root {rootId} 0 R");
        if (infoId.HasValue && objects.ContainsKey(infoId.Value)) trailer.Append($" /Info {infoId.Value} 0 R");
        if (encryptId.HasValue) trailer.Append($" /Encrypt {encryptId.Value} 0 R");
        if (fileId is not null)
        {
            string hexId = Convert.ToHexString(fileId);
            trailer.Append($" /ID [<{hexId}> <{hexId}>]");
        }
        trailer.Append($" >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        WriteAscii(ms, trailer.ToString());
        return ms.ToArray();
    }

    private static int BuildPermissionFlags(PdfPermissions permissions)
    {
        // ISO 32000-1 Table 22: 保留位 1-2 为 0，位 7-8 为 1，位 13-32 为 1（-3904 = 0xFFFFF0C0）。
        int flags = unchecked((int)0xFFFFF0C0);
        if (permissions.HasFlag(PdfPermissions.AllowPrint)) flags |= (1 << 2) | (1 << 11);
        if (permissions.HasFlag(PdfPermissions.AllowModify)) flags |= (1 << 3) | (1 << 8) | (1 << 10);
        if (permissions.HasFlag(PdfPermissions.AllowCopy)) flags |= (1 << 4) | (1 << 9);
        if (permissions.HasFlag(PdfPermissions.AllowAnnotations)) flags |= (1 << 5) | (1 << 8);
        return flags;
    }

    private static byte[] PadPassword(string password)
    {
        byte[] raw = Encoding.Latin1.GetBytes(password);
        byte[] padded = new byte[32];
        int copyLen = Math.Min(32, raw.Length);
        Buffer.BlockCopy(raw, 0, padded, 0, copyLen);
        if (copyLen < 32) Buffer.BlockCopy(PasswordPadding, 0, padded, copyLen, 32 - copyLen);
        return padded;
    }

    private static byte[] ComputeOwnerEntry(string ownerPassword, string userPassword)
    {
        byte[] hash = MD5.HashData(PadPassword(ownerPassword));
        for (int i = 0; i < 50; i++) hash = MD5.HashData(hash);

        byte[] rc4Key = hash[..16];
        byte[] result = Rc4(rc4Key, PadPassword(userPassword));
        for (int i = 1; i <= 19; i++)
        {
            byte[] iterKey = new byte[16];
            for (int k = 0; k < 16; k++) iterKey[k] = (byte)(rc4Key[k] ^ i);
            result = Rc4(iterKey, result);
        }

        return result;
    }

    private static byte[] ComputeFileEncryptionKey(string userPassword, byte[] ownerEntry, int permFlags, byte[] fileId)
    {
        using MemoryStream buf = new();
        buf.Write(PadPassword(userPassword));
        buf.Write(ownerEntry);
        buf.Write(BitConverter.GetBytes(permFlags));
        buf.Write(fileId);
        byte[] hash = MD5.HashData(buf.ToArray());
        for (int i = 0; i < 50; i++) hash = MD5.HashData(hash[..16]);
        return hash[..16];
    }

    private static byte[] ComputeUserEntry(byte[] fileKey, byte[] fileId)
    {
        using MemoryStream buf = new();
        buf.Write(PasswordPadding);
        buf.Write(fileId);
        byte[] hash = MD5.HashData(buf.ToArray());
        byte[] result = Rc4(fileKey, hash);
        for (int i = 1; i <= 19; i++)
        {
            byte[] iterKey = new byte[fileKey.Length];
            for (int k = 0; k < fileKey.Length; k++) iterKey[k] = (byte)(fileKey[k] ^ i);
            result = Rc4(iterKey, result);
        }

        byte[] entry = new byte[32];
        Buffer.BlockCopy(result, 0, entry, 0, 16);
        return entry;
    }

    private static byte[] ComputeObjectKey(byte[] fileKey, int objId, int genNum)
    {
        byte[] input = new byte[fileKey.Length + 5];
        Buffer.BlockCopy(fileKey, 0, input, 0, fileKey.Length);
        input[fileKey.Length] = (byte)(objId & 0xFF);
        input[fileKey.Length + 1] = (byte)((objId >> 8) & 0xFF);
        input[fileKey.Length + 2] = (byte)((objId >> 16) & 0xFF);
        input[fileKey.Length + 3] = (byte)(genNum & 0xFF);
        input[fileKey.Length + 4] = (byte)((genNum >> 8) & 0xFF);
        byte[] hash = MD5.HashData(input);
        int keyLen = Math.Min(fileKey.Length + 5, 16);
        return hash[..keyLen];
    }

    /// <summary>加密单个 PDF 间接对象中的所有流正文与字符串字面量/十六进制字符串。</summary>
    private static byte[] EncryptPdfObject(byte[] objBytes, byte[] objKey)
    {
        // ParsePdf 已去除对象尾部换行。只有实际以 endstream 结束的对象才可能携带流，
        // 普通注释中的网址路径也可能合法地包含 stream 和 endstream 两个单词。
        ReadOnlySpan<byte> body = ((ReadOnlySpan<byte>)objBytes).TrimEnd(" \t\r\n"u8);
        int streamPos = body.EndsWith("endstream"u8) ? body.IndexOf("stream"u8) : -1;
        if (streamPos >= 0)
        {
            int dataStart = streamPos + 6;
            if (dataStart < objBytes.Length && objBytes[dataStart] == (byte)'\r' && dataStart + 1 < objBytes.Length && objBytes[dataStart + 1] == (byte)'\n') dataStart += 2;
            else if (dataStart < objBytes.Length && objBytes[dataStart] == (byte)'\n') dataStart++;

            int endStreamPos = body.Length - "endstream"u8.Length;
            if (endStreamPos > dataStart)
            {
                int dataEnd = endStreamPos;
                if (dataEnd > dataStart && objBytes[dataEnd - 1] == (byte)'\n') dataEnd--;
                if (dataEnd > dataStart && objBytes[dataEnd - 1] == (byte)'\r') dataEnd--;

                byte[] headerPart = EncryptStringsInNonStream(objBytes[..streamPos], objKey);
                byte[] encryptedStream = Rc4(objKey, objBytes[dataStart..dataEnd]);

                using MemoryStream ms = new();
                ms.Write(headerPart);
                ms.Write(objBytes, streamPos, dataStart - streamPos);
                ms.Write(encryptedStream);
                ms.Write(objBytes, dataEnd, objBytes.Length - dataEnd);
                return ms.ToArray();
            }
        }

        return EncryptStringsInNonStream(objBytes, objKey);
    }

    private static byte[] EncryptStringsInNonStream(byte[] bytes, byte[] objKey)
    {
        using MemoryStream output = new(bytes.Length + 32);
        int i = 0;
        while (i < bytes.Length)
        {
            if (bytes[i] == (byte)'(')
            {
                int end = ParseLiteralString(bytes, i, out byte[] unescaped);
                byte[] encrypted = Rc4(objKey, unescaped);
                WriteAscii(output, "<" + Convert.ToHexString(encrypted) + ">");
                i = end;
            }
            else if (bytes[i] == (byte)'<' && (i + 1 >= bytes.Length || bytes[i + 1] != (byte)'<'))
            {
                int close = Array.IndexOf(bytes, (byte)'>', i + 1);
                if (close > i)
                {
                    string hex = Encoding.Latin1.GetString(bytes, i + 1, close - i - 1);
                    byte[] raw = DecodePdfHex(hex);
                    byte[] encrypted = Rc4(objKey, raw);
                    WriteAscii(output, "<" + Convert.ToHexString(encrypted) + ">");
                    i = close + 1;
                }
                else
                {
                    output.WriteByte(bytes[i++]);
                }
            }
            else if (bytes[i] == (byte)'<' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'<')
            {
                output.WriteByte((byte)'<');
                output.WriteByte((byte)'<');
                i += 2;
            }
            else
            {
                output.WriteByte(bytes[i++]);
            }
        }

        return output.ToArray();
    }

    private static int ParseLiteralString(byte[] bytes, int start, out byte[] unescaped)
    {
        using MemoryStream ms = new();
        int depth = 0;
        int i = start;
        while (i < bytes.Length)
        {
            byte b = bytes[i++];
            if (b == (byte)'(')
            {
                if (depth > 0) ms.WriteByte(b);
                depth++;
            }
            else if (b == (byte)')')
            {
                depth--;
                if (depth == 0) break;
                ms.WriteByte(b);
            }
            else if (b == (byte)'\\' && i < bytes.Length)
            {
                byte esc = bytes[i++];
                switch (esc)
                {
                    case (byte)'n': ms.WriteByte((byte)'\n'); break;
                    case (byte)'r': ms.WriteByte((byte)'\r'); break;
                    case (byte)'t': ms.WriteByte((byte)'\t'); break;
                    case (byte)'b': ms.WriteByte((byte)'\b'); break;
                    case (byte)'f': ms.WriteByte((byte)'\f'); break;
                    case (byte)'\r': if (i < bytes.Length && bytes[i] == (byte)'\n') i++; break;
                    case (byte)'\n': break;
                    case >= (byte)'0' and <= (byte)'7':
                        int oct = esc - (byte)'0';
                        for (int k = 0; k < 2 && i < bytes.Length && bytes[i] is >= (byte)'0' and <= (byte)'7'; k++)
                        {
                            oct = (oct * 8) + (bytes[i++] - (byte)'0');
                        }
                        ms.WriteByte((byte)(oct & 0xFF));
                        break;
                    default: ms.WriteByte(esc); break;
                }
            }
            else
            {
                ms.WriteByte(b);
            }
        }

        unescaped = ms.ToArray();
        return i;
    }

    private static byte[] DecodePdfHex(string hex)
    {
        StringBuilder cleaned = new(hex.Length);
        foreach (char c in hex)
        {
            if (Uri.IsHexDigit(c)) cleaned.Append(c);
        }

        if (cleaned.Length % 2 == 1) cleaned.Append('0');
        return cleaned.Length == 0 ? [] : Convert.FromHexString(cleaned.ToString());
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        byte[] s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        int j = 0;
        for (int i = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
        }

        byte[] output = new byte[data.Length];
        int x = 0, y = 0;
        for (int idx = 0; idx < data.Length; idx++)
        {
            x = (x + 1) & 255;
            y = (y + s[x]) & 255;
            (s[x], s[y]) = (s[y], s[x]);
            output[idx] = (byte)(data[idx] ^ s[(s[x] + s[y]) & 255]);
        }

        return output;
    }

    /// <summary>编码书签和签名字典中的 Unicode 文本，避免业务字符串参与 PDF 语法。</summary>
    /// <param name="text">原始文字。</param>
    /// <returns>含字节序标记和尖括号的 PDF 字符串。</returns>
    internal static string EncodePdfUtf16BeHex(string text)
    {
        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(text);
        return "<FEFF" + Convert.ToHexString(utf16) + ">";
    }

    private static void WriteAscii(Stream stream, string text)
    {
        byte[] bytes = Encoding.Latin1.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    [GeneratedRegex(@"/Root\s+(\d+)\s+0\s+R")]
    private static partial Regex RootRefRegex();

    [GeneratedRegex(@"/Info\s+(\d+)\s+0\s+R")]
    private static partial Regex InfoRefRegex();

    [GeneratedRegex(@"/Pages\s+(\d+)\s+0\s+R")]
    private static partial Regex PagesRefRegex();

    [GeneratedRegex(@"/Kids\s*\[([^\]]*)\]")]
    private static partial Regex KidsArrayRegex();

    [GeneratedRegex(@"(\d+)\s+0\s+R")]
    private static partial Regex ObjRefRegex();

    [GeneratedRegex(@"(?:^|\r?\n)(\d+)\s+0\s+obj\b")]
    private static partial Regex ObjHeaderRegex();

    private sealed record ParsedPdf(Dictionary<int, byte[]> Objects, int RootId, int? InfoId);

    private sealed class OutlineEntry(int objId, int parentId, LayoutOutlineNode node)
    {
        public int ObjId { get; } = objId;
        public int ParentId { get; } = parentId;
        public LayoutOutlineNode Node { get; } = node;
        public int? PrevId { get; set; }
        public int? NextId { get; set; }
        public int? FirstChildId { get; set; }
        public int? LastChildId { get; set; }
        public int DescendantCount { get; set; }
    }
}
