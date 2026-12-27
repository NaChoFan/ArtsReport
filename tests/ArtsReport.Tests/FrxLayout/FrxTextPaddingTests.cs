using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using SkiaSharp;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>核对普通文本的原生留白、窄列裁切和测量，不依赖业务日期格式或模板脚本。</summary>
public sealed class FrxTextPaddingTests
{
    /// <summary>原生缺省值、显式四边、显式零与旧产品默认值在三个模板格式间保持区分。</summary>
    /// <param name="format">经过的中间模板格式。</param>
    /// <returns>保存、重开并检查准备页的任务。</returns>
    [Theory]
    [InlineData(TemplateFormat.Frx)]
    [InlineData(TemplateFormat.Json)]
    [InlineData(TemplateFormat.Xml)]
    public async Task TextInsetsRoundTripThroughAllTemplateFormats(TemplateFormat format)
    {
        var report = await ReadAsync("""
            <TextObject Name="Default" Text="Default"/>
            <TextObject Name="Custom" Text="Custom" Padding="3.78,7.56,11.34,15.12"/>
            <TextObject Name="None" Text="None" Padding="0,0,0,0" ArtsReport.LegacyPadding="true"/>
            <TextObject Name="Old" Text="Old" ArtsReport.LegacyPadding="true"/>
            """);
        IReportTemplateSerializer serializer = format switch
        {
            TemplateFormat.Json => new JsonReportTemplateSerializer(),
            TemplateFormat.Xml => new XmlReportTemplateSerializer(),
            _ => new FrxReportTemplateSerializer(),
        };
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        var reopened = await serializer.ReadAsync(saved, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new());
        var values = layout.Pages[0].Bands[0].Components.Select(item => Assert.IsType<TextLayoutContent>(item.Content).Padding).ToArray();
        Assert.Equal(2 / 3.78, values[0]!.Left, 8);
        Assert.Equal(2 / 3.78, values[0]!.Right, 8);
        Assert.Equal(0, values[0]!.Top + values[0]!.Bottom);
        var custom = Assert.IsType<ReportPadding>(values[1]);
        Assert.Equal([1d, 2d, 3d, 4d], new[] { custom.Left, custom.Top, custom.Right, custom.Bottom }.Select(value => Math.Round(value, 6)));
        Assert.NotSame(Assert.IsType<TextObject>(reopened.Pages[0].Bands[0].Components[1]).Padding, custom);
        Assert.Equal(0, values[2]!.Left + values[2]!.Right);
        Assert.Null(values[3]);
    }

    /// <summary>窄列禁止换行时按内容框裁切，不覆盖相邻边线，不改写原文或悄悄缩小指定字号。</summary>
    /// <param name="alignment">左对齐、居中或右对齐，长文本的越界方向不同。</param>
    /// <returns>检查实际网格内像素的任务。</returns>
    [Theory]
    [InlineData("Left")]
    [InlineData("Center")]
    [InlineData("Right")]
    public async Task NoWrapKeepsTimestampInsideContentBox(string alignment)
    {
        const string value = "2026-06-15 09:30:00";
        var report = await ReadAsync($"""
            <TextObject Name="Stamp" Text="{value}" Font="Arial, 10pt" Width="75.6" Height="37.8"
              HorzAlign="{alignment}" VertAlign="Center" WordWrap="false" Padding="11.34,0,11.34,0"/>
            """);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var stamp = layout.Pages[0].Bands[0].Components[0];
        var text = Assert.IsType<TextLayoutContent>(stamp.Content);
        Assert.Equal(value, text.Text);
        Assert.False(text.WordWrap);
        Assert.Equal(10, stamp.FontSize);
        Assert.Equal(20, stamp.Bounds.Width, 5);
        using var bitmap = SKBitmap.Decode((await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        int left = (int)Math.Floor(LayoutUnitConverter.MillimetersToPixels(stamp.Bounds.Left + 3));
        int right = (int)Math.Ceiling(LayoutUnitConverter.MillimetersToPixels(stamp.Bounds.Right - 3));
        var ink = Enumerable.Range(0, bitmap.Width).Where(x =>
            Enumerable.Range(0, bitmap.Height).Any(y => bitmap.GetPixel(x, y).Red < 180)).ToArray();
        Assert.NotEmpty(ink);
        Assert.InRange(ink.Min(), left, right);
        Assert.InRange(ink.Max(), left, right);
    }

    /// <summary>旧桌面模式保留模板中的段落终止符，仅在准备时扣除末尾一个换行，按外框裁剪。</summary>
    /// <param name="suffix">XML 属性中的换行表示。</param>
    /// <param name="expected">应在内容框内居中的文字。</param>
    /// <returns>分别检查两种准备策略及源模型的任务。</returns>
    [Theory]
    [InlineData("&#13;&#10;", "甲")]
    [InlineData("&#10;", "甲")]
    [InlineData("&#13;", "甲")]
    [InlineData("&#13;&#10;&#13;&#10;", "甲\r\n")]
    [InlineData("&#10;&#10;乙&#10;", "甲\n\n乙")]
    public async Task LegacyParagraphEndDoesNotAddAPhantomLine(string suffix, string expected)
    {
        var report = await ReadAsync($"""
            <TextObject Name="Caption" Text="甲{suffix}" VertAlign="Center" Height="18.9" WordWrap="false"/>
            """);
        var source = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        string original = source.Text;
        foreach (bool legacy in new[] { true, false })
        {
            var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { UseLegacyTextLayout = legacy });
            var content = Assert.IsType<TextLayoutContent>(layout.Pages[0].Bands[0].Components[0].Content);
            Assert.Equal(legacy ? expected : original, content.Text);
            Assert.Equal(legacy, content.ClipToObjectBounds);
            Assert.Equal(original, source.Text);
        }
    }

    /// <summary>显式水平留白应参与换行和自动宽度，垂直留白只增加一次。</summary>
    /// <returns>核对以毫米表示的最终文本外框的任务。</returns>
    [Fact]
    public async Task AutoSizeUsesTheSamePaddingAsDrawing()
    {
        var report = await ReadAsync("""
            <TextObject Name="Wrap" Text="甲乙丙" Width="45.36" Height="3.78" CanGrow="true" Font="Arial, 10pt" Padding="7.56,3.78,7.56,3.78"/>
            <TextObject Name="Small" Text="A" AutoWidth="true" Padding="0,0,0,0"/>
            <TextObject Name="Large" Text="A" AutoWidth="true" Padding="7.56,0,11.34,0"/>
            """);
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var parts = layout.Pages[0].Bands[0].Components;
        Assert.Equal(2 + 2 * 10 * 25.4 / 72 * 1.2, parts[0].Bounds.Height, 5);
        Assert.Equal(5, parts[2].Bounds.Width - parts[1].Bounds.Width, 5);
    }

    /// <summary>原生非法留白不得进入绘图，也不能悄悄变成缺省值。</summary>
    /// <param name="padding">项数错误、负值或非有限数值的四边声明。</param>
    /// <returns>核对导入失败的任务。</returns>
    [Theory]
    [InlineData("1,2,3")]
    [InlineData("0,-1,0,0")]
    [InlineData("0,0,NaN,0")]
    public async Task RejectsInvalidPadding(string padding)
    {
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync($"<TextObject Padding=\"{padding}\"/>"));
    }

    /// <summary>构造无脚本的最小单页标题带，用严格加载选项导入。</summary>
    /// <param name="components">由测试定义的文本对象 XML。</param>
    /// <returns>读取的报表模型。</returns>
    private static async Task<ReportDocument> ReadAsync(string components)
    {
        string xml = $"""
            <Report><ReportPage Name="Paper" PaperWidth="50" PaperHeight="50">
              <ReportTitleBand Name="Title" Height="75.6">{components}</ReportTitleBand>
            </ReportPage></Report>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
}
