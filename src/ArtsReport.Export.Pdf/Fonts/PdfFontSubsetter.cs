using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace ArtsReport.Export.Pdf;

/// <summary>保留原字形编号的TrueType子集准备；不替换字体、不改文字轮廓，调用方须检查整形等价后使用。</summary>
internal static class PdfFontSubsetter
{
    private const int MaximumFontBytes = 64 * 1024 * 1024;

    /// <summary>只消费宿主已解析的字体和实际Unicode/整形字形；不读路径或下载字体。失败给出原因，嵌入受限不能无条件退回原字体。</summary>
    internal static PdfFontSubsetResult Create(SKTypeface typeface, IReadOnlyCollection<uint> unicodes, IReadOnlyCollection<ushort> glyphs)
    {
        ArgumentNullException.ThrowIfNull(typeface); ArgumentNullException.ThrowIfNull(unicodes); ArgumentNullException.ThrowIfNull(glyphs);
        if (unicodes.Any(value => value > 0x10ffff || value is >= 0xd800 and <= 0xdfff)) throw new ArgumentException("字体子集含非法Unicode码点。");
        byte[]? os2 = typeface.GetTableData(0x4f532f32u);
        if (GetRestriction(os2) is string restriction) return new(null, restriction);
        uint[] tags = typeface.GetTableTags();
        // AAT/Graphite布局和非TrueType本阶段不重写，避免破坏不被当前HarfBuzz子集支持的整形表。
        if (!tags.Contains(0x676c7966u) || tags.Any(tag => tag is 0x6d6f7278u or 0x6d6f7274u or 0x6b657278u or 0x53696c66u or
            0x434f4c52u or 0x43424454u or 0x73626978u or 0x53564720u)) // 彩色/位图/SVG字形本阶段保留原字体，不能只比较轮廓度量。
            return new(null, "UnsupportedOutlineOrLayout");
        using SKStreamAsset? stream = typeface.OpenStream(out int collectionIndex);
        if (stream is null || collectionIndex < 0 || stream.Length <= 0 || stream.Length > MaximumFontBytes) return new(null, "FontStreamUnavailableOrTooLarge");
        using SKData data = SKData.Create(stream);
        byte[] bytes = data.ToArray();
        IntPtr blob = IntPtr.Zero, face = IntPtr.Zero, input = IntPtr.Zero, subset = IntPtr.Zero, output = IntPtr.Zero;
        try
        {
            // 既有HarfBuzzSharp装载器先解析随运行时发布的本机库，不新增程序搜索路径。
            using HarfBuzzSharp.Buffer ensureLoaded = new();
            blob = PdfFontSubsetNative.BlobCreate(bytes, checked((uint)bytes.Length), 0, IntPtr.Zero, IntPtr.Zero); // DUPLICATE，返回前复制托管缓冲。
            if (blob == IntPtr.Zero) return new(null, "NativeBlobRejected");
            face = PdfFontSubsetNative.FaceCreate(blob, checked((uint)collectionIndex));
            input = PdfFontSubsetNative.InputCreate();
            if (face == IntPtr.Zero || input == IntPtr.Zero) return new(null, "NativeAllocationFailed");
            PdfFontSubsetNative.SetFlags(input, 0x00000042u); // RETAIN_GIDS | NOTDEF_OUTLINE；保留缺字框/hinting/GSUB闭包。
            IntPtr unicodeSet = PdfFontSubsetNative.UnicodeSet(input), glyphSet = PdfFontSubsetNative.GlyphSet(input);
            if (unicodeSet == IntPtr.Zero || glyphSet == IntPtr.Zero) return new(null, "NativeSetUnavailable");
            foreach (uint unicode in unicodes) PdfFontSubsetNative.SetAdd(unicodeSet, unicode);
            foreach (ushort glyph in glyphs) PdfFontSubsetNative.SetAdd(glyphSet, glyph);
            if (tags.Contains(0x6b65726eu))
            {
                // HarfBuzz默认删除旧kern表，会让RTF拉丁字距改变。保留原表和GID范围，表内索引不能越过maxp。
                IntPtr unchangedTables = PdfFontSubsetNative.InputSet(input, 2), droppedTables = PdfFontSubsetNative.InputSet(input, 3);
                if (unchangedTables == IntPtr.Zero || droppedTables == IntPtr.Zero || typeface.GlyphCount is <= 0 or > 65535)
                    return new(null, "LegacyKerningCannotBePreserved");
                PdfFontSubsetNative.SetDelete(droppedTables, 0x6b65726eu);
                PdfFontSubsetNative.SetAdd(unchangedTables, 0x6b65726eu);
                PdfFontSubsetNative.SetAdd(glyphSet, checked((uint)(typeface.GlyphCount - 1)));
            }
            subset = PdfFontSubsetNative.Subset(face, input);
            if (subset == IntPtr.Zero) return new(null, "NativeSubsetRejected");
            output = PdfFontSubsetNative.FaceBlob(subset);
            if (output == IntPtr.Zero) return new(null, "NativeOutputInvalid");
            IntPtr buffer = PdfFontSubsetNative.BlobData(output, out uint length);
            if (buffer == IntPtr.Zero || length == 0 || length > MaximumFontBytes) return new(null, "NativeOutputInvalid");
            if (length >= bytes.Length) return new(null, "SubsetNotSmaller");
            byte[] result = new byte[checked((int)length)]; Marshal.Copy(buffer, result, 0, result.Length);
            using SKData subsetData = SKData.CreateCopy(result);
            using SKTypeface? reopened = SKTypeface.FromData(subsetData);
            return reopened is null ? new(null, "SubsetCannotReopen") : new(result, "Created");
        }
        catch (DllNotFoundException) { return new(null, "NativeLibraryUnavailable"); }
        catch (EntryPointNotFoundException) { return new(null, "NativeSubsetApiUnavailable"); }
        catch (BadImageFormatException) { return new(null, "NativeArchitectureMismatch"); }
        finally
        {
            if (output != IntPtr.Zero) PdfFontSubsetNative.BlobDestroy(output);
            if (subset != IntPtr.Zero) PdfFontSubsetNative.FaceDestroy(subset);
            if (input != IntPtr.Zero) PdfFontSubsetNative.InputDestroy(input);
            if (face != IntPtr.Zero) PdfFontSubsetNative.FaceDestroy(face);
            if (blob != IntPtr.Zero) PdfFontSubsetNative.BlobDestroy(blob);
        }
    }

    /// <summary>遵守字体OS/2的禁止子集标志；不据此宣称其他嵌入/商业使用许可已获授权。</summary>
    internal static bool AllowsSubsetting(byte[]? os2) => GetRestriction(os2) is null;

    internal static string? GetRestriction(byte[]? os2)
    {
        if (os2 is not { Length: >= 10 }) return "EmbeddingPermissionsUnknown";
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(8, 2));
        if ((flags & 0x0002) != 0) return "EmbeddingRestricted";
        if ((flags & 0x0200) != 0) return "BitmapOnlyEmbedding";
        return (flags & 0x0100) != 0 ? "FontDisallowsSubsetting" : null;
    }
}

/// <summary>准备结果；无内容须按原因保留原字体或拒绝嵌入，不能当作空字体继续绘制。</summary>
internal sealed record PdfFontSubsetResult(byte[]? Content, string Reason);
