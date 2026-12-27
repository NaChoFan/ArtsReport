using System.Security.Cryptography;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Barcodes;

/// <summary>用独立编码器生成的标准矩阵校验 QR 的功能模块、码字交错、等级、版本和文本编码。</summary>
public sealed class QrEncodingTests
{
    /// <summary>固定向量来自 ZXing.Net 0.16.10 的 QRCodeWriter，零静区、字节模式、掩码 0，按行将模块写为 0/1 字节。</summary>
    /// <param name="level">待测纠错等级。</param>
    /// <param name="length">以 test 开头、其余填 a 的 ASCII 样本长度，零表示使用带 UTF-8 ECI 的多语样本。</param>
    /// <param name="side">不含静区的预期边长。</param>
    /// <param name="expected">独立参考矩阵的完整摘要，能捕获尺寸相同但不可读的图案。</param>
    [Theory]
    [InlineData(QrErrorCorrectionLevel.Low, 17, 21, "CEC3A376325784DD1A136539493641081C31422E09F97A3FEBE695138AC55446")]
    [InlineData(QrErrorCorrectionLevel.Medium, 122, 45, "A99C33CF376096E92CDBB0D500EA23D22CA956228E0B9B62F7C2F0636BD0F2A6")]
    [InlineData(QrErrorCorrectionLevel.Quartile, 322, 81, "24D3E42A64672CB9F87FE08533A3577BC65330855D9E9478DAC87387E29F99F6")]
    [InlineData(QrErrorCorrectionLevel.High, 280, 85, "388DEB19D4D7193D749F4DB151E038161393EA3226B86FFC19818539234F3216")]
    [InlineData(QrErrorCorrectionLevel.Low, 1952, 145, "078F93F97E9498C01B0903BDD7EB33FD5264C9E855AD50EA5BA06E47E3991C54")]
    [InlineData(QrErrorCorrectionLevel.Low, 2953, 177, "228DA2A8809D6A4629D41D6D5FD70B9C5E6409AF47042A94158FC36E515B0467")]
    [InlineData(QrErrorCorrectionLevel.Medium, 2331, 177, "D1EA45BAB82E51229E93DD3DE0979A5F102BB1491EA44FA8CE108D8E62748245")]
    [InlineData(QrErrorCorrectionLevel.Quartile, 1663, 177, "37ACB2581023A0746DB3F215FF8FBF925E95E30A9BA7203945615B83FA6C724E")]
    [InlineData(QrErrorCorrectionLevel.High, 1273, 177, "E01561B49CDBB1ADA5213507AC377461B221872B86388507EB2FC055CA0AE3E2")]
    [InlineData(QrErrorCorrectionLevel.High, 0, 29, "5AAABCB7877C182BD3C7F58DDDE248864AAC181B33CA17B8DA4DA565A70DD938")]
    public void MatrixMatchesReference(QrErrorCorrectionLevel level, int length, int side, string expected)
    {
        string payload = length == 0 ? " 早安 QR 🌏\r\n" : "test" + new string('a', length - 4);
        BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.QrCode, QrErrorCorrection = level }, payload);
        Assert.Null(result.DiagnosticMessage);
        Assert.Equal(side, result.MatrixSize);
        byte[] modules = result.Modules.Select(bit => (byte)(bit ? 1 : 0)).ToArray();
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(modules)));
    }

    /// <summary>ASCII 超限一字节和 UTF-8 ECI 头挤占最后一字节时均拒绝，不生成截断的二维码。</summary>
    /// <param name="level">纠错等级。</param>
    /// <param name="capacity">该等级 40 版 ASCII 字节容量。</param>
    [Theory]
    [InlineData(QrErrorCorrectionLevel.Low, 2953)]
    [InlineData(QrErrorCorrectionLevel.Medium, 2331)]
    [InlineData(QrErrorCorrectionLevel.Quartile, 1663)]
    [InlineData(QrErrorCorrectionLevel.High, 1273)]
    public void ByteLimitsIncludeEci(QrErrorCorrectionLevel level, int capacity)
    {
        BarcodeObject model = new() { Kind = BarcodeKind.QrCode, QrErrorCorrection = level };
        string multilingual = "中" + new string('a', capacity - 4);
        Assert.Equal(177, BarcodePatternGenerator.CreateContent(model, multilingual).MatrixSize);
        foreach (string value in new[] { new string('a', capacity + 1), multilingual + "a" })
        {
            BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(model, value);
            Assert.Empty(result.Modules);
            Assert.Equal(0, result.MatrixSize);
            Assert.Contains("Version 40", result.DiagnosticMessage);
        }
    }
}
