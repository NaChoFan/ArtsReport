using System.Text;
using System.Xml.Linq;
using ArtsReport.Integration;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>准备图片格式声明与最终字节分离；夹具自编，不冒充商业程序集输出。</summary>
public sealed class FpxImageFormatTests
{
    /// <summary>原生格式声明不会重新转码已准备的字节，但再次保存保留声明，不能静默丢弃。</summary>
    [Theory]
    [InlineData("Png")]
    [InlineData("Jpeg")]
    [InlineData("Gif")]
    [InlineData("Bmp")]
    public async Task PreservesDeclaredFormatWithoutReencodingPreparedBytes(string format)
    {
        string bytes = FpxPictureTests.Png();
        using var stream = Input($"<preparedreport><pages><ReportPage><DataBand><PictureObject ImageFormat='{format}' ImageIndex='0'/></DataBand></ReportPage></pages><blobstore><item Stream='{bytes}'/></blobstore></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(stream);
        Assert.Equal("data:image/png;base64," + bytes, Assert.IsType<PictureLayoutContent>(report.PreparedPages!.Pages[0].Bands[0].Components[0].Content).Source);
        using MemoryStream output = new(); await report.SavePreparedAsync(output); output.Position = 0;
        XDocument xml = XDocument.Load(output);
        Assert.Equal(format, xml.Descendants("PictureObject").Single().Attribute("ImageFormat")?.Value);
        Assert.Equal(bytes, xml.Descendants("blobstore").Single().Element("item")?.Attribute("Stream")?.Value);
    }

    /// <summary>未知/未支持的格式声明仍明确拒绝，不把数字或空值自动当成PNG。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("999")]
    [InlineData("Unknown")]
    [InlineData("Tiff")]
    public async Task RejectsUnmappedFormatDeclaration(string format)
    {
        using var stream = Input($"<preparedreport><pages><ReportPage><DataBand><PictureObject Name='Logo' ImageFormat='{format}' Image='{FpxPictureTests.Png()}'/></DataBand></ReportPage></pages></preparedreport>");
        using Report report = new(); var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(stream));
        Assert.Equal("Logo", error.Data["FpxObjectName"]); Assert.False(report.IsPrepared);
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));
}
