using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Pdf;

/// <summary>从最终 PDF 提取签名和实际字节范围，独立验签并检查错误路径不会返回未签名文件。</summary>
public sealed class PdfSignatureTests
{
    /// <summary>自签证书只用于本次测试，不进入系统信任库。校验文档、交叉引用表和尾部均被签名覆盖。</summary>
    /// <returns>签署、读取和验证 PDF 的异步任务。</returns>
    [Fact]
    public async Task FinalPdfVerifiesDetachedSignatureAndRetainsLinksAndOutlines()
    {
        using var key = RSA.Create(2048);
        using var certificate = Certificate(key);
        using var cancellation = new CancellationTokenSource();
        int calls = 0;
        var options = new PdfExportOptions
        {
            Signature = new((data, token) =>
            {
                Assert.Equal(cancellation.Token, token);
                calls++;
                return Sign(data, certificate, true);
            })
            {
                Reason = "批准 > /Contents (不可注入)", Location = "上海",
                SigningTime = new DateTimeOffset(2026, 1, 2, 9, 30, 0, TimeSpan.FromHours(8)),
            },
        };
        byte[] bytes = (await new PdfReportExporter().RenderAsync(Context(options), cancellation.Token)).Content;
        Assert.Equal(1, calls);
        string pdf = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/AcroForm << /Fields [", pdf);
        Assert.Contains("/Subtype /Widget /FT /Sig", pdf);
        Assert.Contains("/SubFilter /adbe.pkcs7.detached", pdf);
        Assert.Contains("/M (D:20260102013000Z)", pdf);
        Assert.Contains("/Outlines ", pdf);
        Assert.Contains("/Subtype /Link", pdf);
        Assert.Contains("/URI (https://example.org/report)", pdf);
        Assert.DoesNotContain("不可注入", pdf);
        var widget = Regex.Match(pdf, @"(\d+) 0 obj\s*<< /Type /Annot /Subtype /Widget");
        Assert.True(widget.Success);
        Assert.Contains($"/Fields [{widget.Groups[1].Value} 0 R]", pdf);
        Assert.Matches(@"/Annots\s*\[\s*\d+ 0 R\s+" + widget.Groups[1].Value + @" 0 R\s*\]", pdf);

        Match range = Regex.Match(pdf, @"/ByteRange \[0 (\d+) (\d+) (\d+)\] /Contents ");
        Assert.True(range.Success);
        int firstLength = int.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture);
        int secondOffset = int.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture);
        int secondLength = int.Parse(range.Groups[3].Value, CultureInfo.InvariantCulture);
        Assert.Equal(range.Index + range.Length, firstLength);
        Assert.Equal(firstLength + 2 * options.Signature.ReservedBytes + 2, secondOffset);
        Assert.Equal(bytes.Length, secondOffset + secondLength);
        Assert.Equal('<', pdf[firstLength]);
        Assert.Equal('>', pdf[secondOffset - 1]);
        Assert.Contains("startxref", pdf[secondOffset..], StringComparison.Ordinal);

        byte[] slot = Convert.FromHexString(pdf[(firstLength + 1)..(secondOffset - 1)]);
        byte[] cms = new AsnReader(slot, AsnEncodingRules.DER).ReadEncodedValue().ToArray();
        Assert.All(slot.Skip(cms.Length), b => Assert.Equal(0, b));
        byte[] data = [.. bytes.AsSpan(0, firstLength), .. bytes.AsSpan(secondOffset, secondLength)];
        var verifier = new SignedCms(new ContentInfo(data), detached: true);
        verifier.Decode(cms);
        verifier.CheckSignature(verifySignatureOnly: true);
        Assert.Equal(certificate.Thumbprint, Assert.Single(verifier.Certificates.Cast<X509Certificate2>()).Thumbprint);
        data[^3] ^= 1;
        var altered = new SignedCms(new ContentInfo(data), detached: true);
        altered.Decode(cms);
        Assert.ThrowsAny<CryptographicException>(() => altered.CheckSignature(verifySignatureOnly: true));
    }

    /// <summary>拒绝不兼容的加密、归档、无效预留值和空白页面树，不调用外部签名器。</summary>
    /// <returns>异常路径回归任务。</returns>
    [Fact]
    public async Task RejectsIncompatibleModesBeforeInvokingSigner()
    {
        var exporter = new PdfReportExporter();
        var signature = new PdfSignatureOptions((_, _) => throw new InvalidOperationException("不应调用签名器"));
        foreach (var options in new PdfExportOptions[]
        {
            new() { Signature = signature, PdfA = true },
            new() { Signature = signature, OwnerPassword = "owner" },
            new() { Signature = signature, UserPassword = "reader" },
            new() { Signature = new(signature.CreateDetachedCms) { ReservedBytes = 16 } },
            new() { Signature = new(signature.CreateDetachedCms) { ReservedBytes = int.MaxValue } },
        })
            await Assert.ThrowsAsync<ReportRenderingException>(() => exporter.RenderAsync(Context(options)));
        await Assert.ThrowsAsync<ReportRenderingException>(() =>
            exporter.RenderAsync(new() { FormatOptions = new PdfExportOptions { Signature = signature } }));
    }

    /// <summary>拒绝空签名、非 DER 数据、超限签名和附带正文的 CMS。签名器只调用一次。</summary>
    /// <returns>无效输出回归任务。</returns>
    [Fact]
    public async Task RejectsInvalidOrEncapsulatedCmsWithoutRetry()
    {
        using var key = RSA.Create(2048);
        using var certificate = Certificate(key);
        var exporter = new PdfReportExporter();
        foreach (byte[] invalid in new byte[][] { [], [1, 2, 3], new byte[16385], Sign("attached"u8.ToArray(), certificate, false) })
        {
            int calls = 0;
            var options = new PdfExportOptions { Signature = new((_, _) => { calls++; return invalid; }) };
            await Assert.ThrowsAsync<ReportRenderingException>(() => exporter.RenderAsync(Context(options)));
            Assert.Equal(1, calls);
        }
        using var cancellation = new CancellationTokenSource();
        var cancelled = new PdfExportOptions { Signature = new((_, _) => { cancellation.Cancel(); return []; }) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporter.RenderAsync(Context(cancelled), cancellation.Token));
    }

    /// <summary>服务 JSON 不可设置或带出进程内签名配置。未请求签名时仍保留原导出路径。</summary>
    /// <returns>默认行为及 JSON 序列化验证任务。</returns>
    [Fact]
    public async Task SignatureIsExcludedFromServerJsonInBothDirections()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var supplied = JsonSerializer.Deserialize<PdfExportOptions>(
            """{"producer":"Allowed","signature":{"createDetachedCms":"remote","privateKey":"ignored","reason":"ignored"}}""", json)!;
        Assert.Equal("Allowed", supplied.Producer);
        Assert.Null(supplied.Signature);
        var local = new PdfExportOptions { Signature = new((_, _) => []) { Reason = "仅供本地" } };
        Assert.DoesNotContain("signature", JsonSerializer.Serialize(local, json), StringComparison.OrdinalIgnoreCase);
        var unsigned = await new PdfReportExporter().RenderAsync(Context(supplied));
        Assert.DoesNotContain("/ByteRange", Encoding.Latin1.GetString(unsigned.Content));
    }

    /// <summary>生成仅在当前进程中使用的临时证书。</summary>
    /// <param name="key">测试密钥。</param>
    /// <returns>调用方负责释放的证书。</returns>
    private static X509Certificate2 Certificate(RSA key)
    {
        var request = new CertificateRequest("CN=ArtsReport Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    }

    /// <summary>使用测试专用的标准 CMS 库，不依赖 PDF 生产代码。</summary>
    /// <param name="data">实际签名载荷。</param>
    /// <param name="certificate">临时证书。</param>
    /// <param name="detached">是否采用分离式签名。</param>
    /// <returns>DER 编码 CMS。</returns>
    private static byte[] Sign(ReadOnlyMemory<byte> data, X509Certificate2 certificate, bool detached)
    {
        var cms = new SignedCms(new ContentInfo(data.ToArray()), detached);
        var signer = new CmsSigner(certificate) { IncludeOption = X509IncludeOption.EndCertOnly };
        cms.ComputeSignature(signer, silent: true);
        return cms.Encode();
    }

    /// <summary>创建首页带链接和大纲的物理页面，覆盖签名域与注释共存的路径。</summary>
    /// <param name="options">文档级选项。</param>
    /// <returns>可以直接交给 PDF 导出器的输入。</returns>
    private static RenderContext Context(PdfExportOptions options) => new()
    {
        Format = RenderFormat.Pdf, FormatOptions = options,
        LayoutDocument = new()
        {
            Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components =
            [
                new() { Bounds = new(15, 25, 30, 8), Content = new ShapeLayoutContent { FillColor = "#ABCDE0" },
                    HyperlinkKind = ReportHyperlinkKind.Url, HyperlinkValue = "https://example.org/report" },
            ] }] }],
            Outlines = [new() { Text = "详情", PageNumber = 1 }],
        },
    };
}
