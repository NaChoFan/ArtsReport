using System.Text.Json.Serialization;

namespace ArtsReport.Export.Pdf;

/// <summary>仅供可信宿主设置的单次 PDF 数字签名配置。证书、私钥以及签名服务凭据由宿主保管。</summary>
public sealed class PdfSignatureOptions
{
    /// <summary>配置分离式 CMS 签名器。回调在文稿和字节范围定稿后同步执行一次。</summary>
    /// <param name="createDetachedCms">接收按 ByteRange 拼接的原始字节和取消令牌，返回包含签名者证书的 DER 编码分离式 CMS，不是摘要、裸签名或 Base64。</param>
    /// <exception cref="ArgumentNullException">没有提供签名回调。</exception>
    public PdfSignatureOptions(Func<ReadOnlyMemory<byte>, CancellationToken, byte[]> createDetachedCms)
    {
        CreateDetachedCms = createDetachedCms ?? throw new ArgumentNullException(nameof(createDetachedCms));
    }

    /// <summary>获取由宿主提供的签名回调。回调抛出的异常将中止导出。</summary>
    [JsonIgnore]
    public Func<ReadOnlyMemory<byte>, CancellationToken, byte[]> CreateDetachedCms { get; }

    /// <summary>为 CMS 预留的二进制字节数，允许 1024 到 1048576，默认 16384。签名过大时直接报错，不重复请求签名。</summary>
    public int ReservedBytes { get; init; } = 16 * 1024;

    /// <summary>可选签名原因，以 Unicode 形式写入签名字典。</summary>
    public string? Reason { get; init; }

    /// <summary>可选签署地点。</summary>
    public string? Location { get; init; }

    /// <summary>由宿主提供的签署时间，按 UTC 写入，不代表可信时间戳。</summary>
    public DateTimeOffset? SigningTime { get; init; }
}
