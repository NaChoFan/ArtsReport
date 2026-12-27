using System.Formats.Asn1;
using System.Text;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Pdf;

/// <summary>只处理本次 Skia 导出的新文档，先登记签名域和定长槽位，写完交叉引用表后再完成签名。</summary>
internal sealed class PdfSigningSession
{
    private const string RangeSpace = "0 0000000000 0000000000 0000000000";
    private readonly PdfSignatureOptions _options;
    private readonly int _rangeOffset;
    private readonly int _contentsOffset;

    /// <summary>将不可见签名字段挂入目录和首页注释，保留已有超链接。</summary>
    /// <param name="options">仅由进程内调用者提供的签名选项。</param>
    /// <param name="objects">本次导出待序列化的对象表。</param>
    /// <param name="rootId">目录对象编号。</param>
    /// <param name="pageId">第一页的对象编号。</param>
    internal PdfSigningSession(PdfSignatureOptions options, Dictionary<int, byte[]> objects, int rootId, int pageId)
    {
        _options = options;
        int fieldId = checked(objects.Keys.Max() + 1);
        ObjectId = checked(fieldId + 1);
        string catalog = Encoding.Latin1.GetString(objects[rootId]);
        if (catalog.Contains("/AcroForm", StringComparison.Ordinal))
            throw new ReportRenderingException("仅支持在新导出的无表单 PDF 中写入单个签名。");
        objects[rootId] = PdfWidgetWriter.AppendDictionaryEntry(catalog, $"/AcroForm << /Fields [{fieldId} 0 R] /SigFlags 3 >>");
        PdfWidgetWriter.AttachWidgets(objects, pageId, $"{fieldId} 0 R");
        objects.Add(fieldId, Encoding.ASCII.GetBytes(
            $"<< /Type /Annot /Subtype /Widget /FT /Sig /T (Signature1) /F 132 /Rect [0 0 0 0] /P {pageId} 0 R /V {ObjectId} 0 R >>"));

        var body = new StringBuilder("<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached");
        if (!string.IsNullOrWhiteSpace(options.Reason)) body.Append(" /Reason ").Append(PdfPostProcessor.EncodePdfUtf16BeHex(options.Reason));
        if (!string.IsNullOrWhiteSpace(options.Location)) body.Append(" /Location ").Append(PdfPostProcessor.EncodePdfUtf16BeHex(options.Location));
        if (options.SigningTime is { } time) body.Append(FormattableString.Invariant($" /M (D:{time.UtcDateTime:yyyyMMddHHmmss}Z)"));
        body.Append(" /ByteRange [");
        _rangeOffset = body.Length;
        body.Append(RangeSpace).Append("] /Contents ");
        _contentsOffset = body.Length;
        body.Append('<').Append('0', options.ReservedBytes * 2).Append("> >>");
        objects.Add(ObjectId, Encoding.ASCII.GetBytes(body.ToString()));
    }

    /// <summary>签名字典的对象编号，避免在 PDF 正文或二进制流中搜索占位符。</summary>
    internal int ObjectId { get; }

    /// <summary>序列化器在真正写出该对象时记录的字典起始偏移。</summary>
    internal int BodyOffset { get; set; }

    /// <summary>拒绝不支持的输出组合，避免用户误得一份未签名文件。</summary>
    /// <param name="options">实际导出参数。</param>
    /// <param name="pageCount">过滤后保留的物理页面数。</param>
    internal static void ValidateOptions(PdfExportOptions options, int pageCount)
    {
        if (options.Signature is not { } signature) return;
        if (options.PdfA || !string.IsNullOrEmpty(options.UserPassword) || !string.IsNullOrEmpty(options.OwnerPassword))
            throw new ReportRenderingException("PDF 数字签名暂不支持与 PDF/A 归档或密码加密同时启用。");
        if (pageCount < 1) throw new ReportRenderingException("PDF 数字签名需要至少一张物理页面。");
        if (signature.ReservedBytes is < 1024 or > 1048576)
            throw new ReportRenderingException("PDF 数字签名的预留空间必须为 1024 至 1048576 字节。");
    }

    /// <summary>确定最后的字节范围，按文件顺序签署除整个 Contents 十六进制字符串外的全部内容。</summary>
    /// <param name="document">已包含交叉引用表、尾部字典和结束标记的完整文件。</param>
    /// <param name="token">交给外部签名器的取消令牌。</param>
    /// <returns>仅回填签名槽、总长度不变的 PDF。</returns>
    internal byte[] Sign(byte[] document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (BodyOffset <= 0) throw new ReportRenderingException("PDF 序列化器未定位签名字典。");
        int firstLength = checked(BodyOffset + _contentsOffset);
        int secondOffset = checked(firstLength + 2 + _options.ReservedBytes * 2);
        int secondLength = document.Length - secondOffset;
        if (secondLength <= 0 || document[firstLength] != '<' || document[secondOffset - 1] != '>')
            throw new ReportRenderingException("PDF 签名内容槽位不完整。");
        string range = FormattableString.Invariant($"0 {firstLength:D10} {secondOffset:D10} {secondLength:D10}");
        Encoding.ASCII.GetBytes(range, document.AsSpan(BodyOffset + _rangeOffset, RangeSpace.Length));

        byte[] payload = new byte[firstLength + secondLength];
        document.AsSpan(0, firstLength).CopyTo(payload);
        document.AsSpan(secondOffset).CopyTo(payload.AsSpan(firstLength));
        token.ThrowIfCancellationRequested();
        byte[] cms = _options.CreateDetachedCms(payload, token);
        token.ThrowIfCancellationRequested();
        if (cms is null || cms.Length == 0 || cms.Length > _options.ReservedBytes)
            throw new ReportRenderingException("PDF 签名器返回了空内容或 CMS 长度超过预留空间。");
        ValidateEnvelope(cms);
        Encoding.ASCII.GetBytes(Convert.ToHexString(cms), document.AsSpan(firstLength + 1, cms.Length * 2));
        return document;
    }

    /// <summary>检查签名器返回的是含证书、签名者和外置数据的 DER SignedData。证书信任和签名验真交给独立验证程序。</summary>
    /// <param name="cms">签名器返回的二进制容器。</param>
    private static void ValidateEnvelope(byte[] cms)
    {
        const string message = "PDF 签名器必须返回含签名者证书的 DER 编码分离式 CMS SignedData。";
        try
        {
            var root = new AsnReader(cms, AsnEncodingRules.DER);
            var info = root.ReadSequence();
            root.ThrowIfNotEmpty();
            if (info.ReadObjectIdentifier() != "1.2.840.113549.1.7.2") throw new ReportRenderingException(message);
            var wrapper = info.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true));
            info.ThrowIfNotEmpty();
            var signed = wrapper.ReadSequence();
            wrapper.ThrowIfNotEmpty();
            signed.ReadIntegerBytes();
            var digests = signed.ReadSetOf();
            digests.ReadSequence().ReadObjectIdentifier();
            var data = signed.ReadSequence();
            if (data.ReadObjectIdentifier() != "1.2.840.113549.1.7.1") throw new ReportRenderingException(message);
            data.ThrowIfNotEmpty();
            var certificates = signed.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 0, true));
            certificates.ReadSequence().ReadSequence();
            if (signed.HasData && signed.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 1)))
                signed.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 1, true));
            var signers = signed.ReadSetOf();
            signers.ReadSequence().ReadIntegerBytes();
            signers.ThrowIfNotEmpty();
            signed.ThrowIfNotEmpty();
        }
        catch (AsnContentException) { throw new ReportRenderingException(message); }
    }

}
