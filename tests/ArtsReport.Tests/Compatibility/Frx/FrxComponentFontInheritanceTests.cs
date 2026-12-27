using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>FRX组合Font不得丢失产品组件的局部字体继承意图；原生无标记模板语义保持。</summary>
public sealed class FrxComponentFontInheritanceTests
{
    /// <summary>字号/粗体等任一局部设置均保留其他空值；显式false和字体族也不得变成继承。</summary>
    [Theory]
    [InlineData(null, 14d, true, null)]
    [InlineData("Microsoft YaHei", null, null, true)]
    [InlineData(null, null, false, false)]
    [InlineData("Arial", 11d, false, true)]
    public async Task ComponentPartialFontRoundTrips(string? family, double? size, bool? bold, bool? italic)
    {
        ReportDocument report = ReportDocumentFactory.CreateBlank();
        report.Pages[0].Bands[1].Components.Add(new TextObject
        {
            Text = "局部字体", FontFamily = family, FontSize = size, Bold = bold, Italic = italic,
        });
        FrxReportTemplateSerializer serializer = new();
        using MemoryStream stream = new();
        await serializer.WriteAsync(report, stream, new());
        stream.Position = 0;
        ReportDocument reopened = await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true });
        TextObject text = Assert.IsType<TextObject>(reopened.Pages[0].Bands[1].Components[0]);
        Assert.Equal(family, text.FontFamily); Assert.Equal(size, text.FontSize);
        Assert.Equal(bold, text.Bold); Assert.Equal(italic, text.Italic);
    }

    /// <summary>没有产品继承扩展的原生Font仍按完整显式字体读取。</summary>
    [Fact]
    public async Task NativeFontRemainsExplicit()
    {
        const string source = "<Report><ReportPage><DataBand><TextObject Font='Arial, 14pt, style=Bold' /></DataBand></ReportPage></Report>";
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new());
        var text = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("Arial", text.FontFamily); Assert.Equal(14, text.FontSize);
        Assert.True(text.Bold); Assert.False(text.Italic);
    }
}
