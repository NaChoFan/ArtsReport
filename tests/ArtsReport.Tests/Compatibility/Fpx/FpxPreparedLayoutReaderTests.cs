using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Export.Pdf;
using ArtsReport.Export.Common;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>按公开结构编写的准备页文本回归；不冒充商业程序集生成或像素级互读认证。</summary>
public sealed class FpxPreparedLayoutReaderTests
{
    /// <summary>纸张/边距使用毫米，带及文字使用原生单位；准备正文不进入表达式或取数流程。</summary>
    [Fact]
    public async Task RestoresAbsoluteGeometryAndLiteralStyledText()
    {
        var result = await ReadAsync("""
            <preparedreport ReportInfo.Name="静态页"><pages><ReportPage PaperWidth="210" PaperHeight="297" LeftMargin="12" TopMargin="14">
            <DataBand Name="Rows" Left="37.8" Top="75.6" Height="37.8" DataSource="NeverQuery">
            <TextObject Name="Literal" Left="7.56" Top="3.78" Width="151.2" Height="18.9" Font="Arial, 12pt, style=Bold, Italic"
             Text="=[Parameters.Secret] [Items.Amount]" TextFill="Red" Fill="#eeddcc" Border.Color="Blue" Border.Lines="Left, Bottom" Border.Width="2"
             Padding="3.78,7.56,11.34,15.12" HorzAlign="Right" VertAlign="Bottom" WordWrap="false" Angle="90" Trimming="EllipsisCharacter" LineHeight="1.2"/>
            </DataBand></ReportPage></pages></preparedreport>
            """);
        var page = Assert.Single(result.Layout.Pages); Assert.Equal(210, page.Width); Assert.Equal(297, page.Height);
        var band = Assert.Single(page.Bands); Assert.Equal(22, band.Bounds.Left, 8); Assert.Equal(34, band.Bounds.Top, 8);
        var component = Assert.Single(band.Components); Assert.Equal(24, component.Bounds.Left, 8); Assert.Equal(35, component.Bounds.Top, 8);
        Assert.Equal(40, component.Bounds.Width, 8); Assert.Equal(5, component.Bounds.Height, 8);
        Assert.True(component.Bold); Assert.True(component.Italic); Assert.Equal(12, component.FontSize);
        Assert.Equal("#ff0000", component.Foreground); Assert.Equal("#eeddcc", component.Background); Assert.Equal("#0000ff", component.BorderColor);
        Assert.Equal(ReportBorderLines.Left | ReportBorderLines.Bottom, component.BorderLines);
        var text = Assert.IsType<TextLayoutContent>(component.Content);
        Assert.Equal("=[Parameters.Secret] [Items.Amount]", text.Text); Assert.True(text.PreserveText); Assert.Null(text.NumericValue);
        Assert.False(text.WordWrap); Assert.Equal(TextHorizontalAlignment.Right, text.HorizontalAlignment); Assert.Equal(TextVerticalAlignment.Bottom, text.VerticalAlignment);
        Assert.Equal(90, text.Angle); Assert.Equal(TextTrimming.EllipsisCharacter, text.Trimming);
        Assert.Equal(0, text.LineHeight); Assert.Equal(1.2 / 96 * 25.4, text.FixedLineHeight, 8);
        Assert.NotNull(text.Padding); Assert.Equal(1, text.Padding.Left, 8); Assert.Equal(2, text.Padding.Top, 8);
        Assert.Equal(3, text.Padding.Right, 8); Assert.Equal(4, text.Padding.Bottom, 8);
    }

    /// <summary>继承原型只继承属性，显式空正文、重复运行节点和隐藏带保持准备结果；原始元数据不丢弃。</summary>
    [Fact]
    public async Task RestoresAliasDeltasWithoutTemplateChildrenOrVisibilityRecalculation()
    {
        var result = await ReadAsync("""
            <preparedreport><pages><p><b><t Text=""/><t Visible="false"/></b></p></pages>
            <sourcepages><ReportPage Name="Page"><DataBand Name="Rows" Visible="false"><TextObject Name="Text" Text="[Items.X]" Width="37.8" Height="18.9"/><TextObject Name="NotPrinted"/></DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.Rows"/><t name="Page0.Text"/></dictionary><outline><item Text="keep"/></outline></preparedreport>
            """);
        var components = Assert.Single(Assert.Single(result.Layout.Pages).Bands).Components;
        Assert.Equal(2, components.Count); Assert.All(components, item => Assert.False(item.IsVisible));
        Assert.Equal("", Assert.IsType<TextLayoutContent>(components[0].Content).Text);
        var second = Assert.IsType<TextLayoutContent>(components[1].Content); Assert.Equal("[Items.X]", second.Text);
        Assert.NotNull(second.Padding); Assert.Equal(2 / 3.78, second.Padding.Left, 8); Assert.Equal(0, second.Padding.Top);
        Assert.NotNull(result.Source.SourceXml.Root!.Element("outline"));
    }

    /// <summary>镜像边距只交换偶数物理页左右，横向缺省纸张与空准备文档不生成虚假组件。</summary>
    [Fact]
    public async Task RestoresLandscapeMirrorAndEmptyDocuments()
    {
        const string page = "<ReportPage Landscape='true' MirrorMargins='true' LeftMargin='12' RightMargin='24'><DataBand><TextObject/></DataBand></ReportPage>";
        var result = await ReadAsync("<preparedreport><pages>" + page + page + "</pages></preparedreport>");
        Assert.Equal(2, result.Layout.Pages.Count);
        Assert.Equal(297, result.Layout.Pages[0].Width); Assert.Equal(210, result.Layout.Pages[0].Height);
        Assert.Equal(12, result.Layout.Pages[0].Bands[0].Bounds.Left); Assert.Equal(24, result.Layout.Pages[1].Bands[0].Bounds.Left);
        Assert.Equal(0, result.Layout.Pages[0].Bands[0].Components[0].Bounds.Width);
        Assert.Empty((await ReadAsync("<preparedreport><pages/></preparedreport>")).Layout.Pages);
    }

    /// <summary>未知外观、类型或坏标量不能悄悄退回模板缺省值，诊断保留实际对象及行位置。</summary>
    [Theory]
    [InlineData("<PictureObject ImageLocation='https://invalid.example/not-requested'/>")]
    [InlineData("<BarcodeObject/>")]
    [InlineData("<TextObject Width='NaN'/>")]
    [InlineData("<TextObject Height='-1'/>")]
    [InlineData("<TextObject Visible='maybe'/>")]
    [InlineData("<TextObject HorzAlign='Justify'/>")]
    [InlineData("<TextObject Border.Lines='256'/>")]
    [InlineData("<TextObject Border.Lines='Surprise'/>")]
    [InlineData("<TextObject Border.Color='UnknownColor'/>")]
    [InlineData("<TextObject Border.Color='Transparent'/>")]
    [InlineData("<TextObject TextFill='Transparent'/>")]
    [InlineData("<TextObject TextFill='128,255,0,0'/>")]
    [InlineData("<TextObject Fill='#000000garbage'/>")]
    [InlineData("<TextObject Padding='-1,0,0,0'/>")]
    [InlineData("<TextObject Padding='1e308,0,0,0'/>")]
    [InlineData("<TextObject Font='Arial, NaNpt'/>")]
    [InlineData("<TextObject Font='Arial, 10pt, style=Underline'/>")]
    [InlineData("<TextObject Unknown='x'/>")]
    [InlineData("<TextObject><Format/></TextObject>")]
    [InlineData("<TextObject>not an attribute</TextObject>")]
    public async Task RejectsUnrestoredObjectsWithSourceDiagnostics(string component)
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync("<preparedreport>\n<pages><ReportPage><DataBand>\n" + component + "</DataBand></ReportPage></pages></preparedreport>"));
        Assert.True(Convert.ToInt32(error.Data["FpxLineNumber"]) >= 3); Assert.NotNull(error.Data["FpxObjectName"]);
    }

    /// <summary>页面无效参数与直接放在页面下的未支持内容不能变成成功空预览。</summary>
    [Theory]
    [InlineData("<ReportPage PaperWidth='0'/>")]
    [InlineData("<ReportPage PaperWidth='20' LeftMargin='15' RightMargin='15'/>")]
    [InlineData("<ReportPage Visible='false'/>")]
    [InlineData("<ReportPage Watermark='true'/>")]
    [InlineData("<ReportPage><TextObject/></ReportPage>")]
    [InlineData("<ReportPage><UnknownBand/></ReportPage>")]
    public async Task RejectsUnsupportedPageShape(string page) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync("<preparedreport><pages>" + page + "</pages></preparedreport>"));

    /// <summary>准备页中四类数据及栏头尾带在读写后保留类型、绝对位置与已冻结的文字。</summary>
    /// <param name="elementName">FPX 准备带的节点名称。</param>
    /// <param name="kind">对应的模型带类型。</param>
    [Theory]
    [InlineData("DataHeaderBand", ReportBandKind.DataHeader)]
    [InlineData("DataFooterBand", ReportBandKind.DataFooter)]
    [InlineData("ColumnHeaderBand", ReportBandKind.ColumnHeader)]
    [InlineData("ColumnFooterBand", ReportBandKind.ColumnFooter)]
    public async Task FrozenHeaderAndFooterBandsRoundTrip(string elementName, ReportBandKind kind)
    {
        var original = await ReadAsync($"""
            <preparedreport><pages><ReportPage LeftMargin="0" TopMargin="0">
            <{elementName} Name="Section" Top="37.8" Height="18.9">
              <TextObject Name="Caption" Width="75.6" Height="18.9" Text="[Frozen.Value]"/>
            </{elementName}></ReportPage></pages></preparedreport>
            """);
        using MemoryStream output = new();
        await new FpxPreparedLayoutWriter().WriteAsync(output, original.Layout, original.Title);
        output.Position = 0;
        var restored = await new FpxPreparedLayoutReader().ReadAsync(output);
        foreach (var document in new[] { original, restored })
        {
            var band = Assert.Single(Assert.Single(document.Layout.Pages).Bands);
            Assert.Equal(kind, band.Kind);
            Assert.Equal("Section", band.SourceName);
            Assert.Equal(10, band.Bounds.Top, 8);
            Assert.Equal(5, band.Bounds.Height, 8);
            var text = Assert.IsType<TextLayoutContent>(Assert.Single(band.Components).Content);
            Assert.Equal("[Frozen.Value]", text.Text);
        }
    }

    /// <summary>HTML定位相对带原点而非重复绝对偏移；留白进入文字视口，PDF/PNG实际生成只在内存中完成。</summary>
    [Fact]
    public async Task RestoredTextRendersWithoutDoubleBandOffsetAndKeepsPadding()
    {
        var result = await ReadAsync("""
            <preparedreport><pages><ReportPage LeftMargin="10" TopMargin="10"><DataBand Top="37.8" Height="37.8">
            <TextObject Left="7.56" Top="3.78" Width="189" Height="30.24" Padding="3.78,7.56,11.34,15.12" Text="literal &amp; &lt;tag&gt;"/>
            </DataBand></ReportPage></pages></preparedreport>
            """);
        RenderContext context = new() { LayoutDocument = result.Layout, Title = result.Title };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        // 页面定位既有输出使用96dpi像素，文字留白使用毫米；测试各自单位，不把布局毫米误写进CSS定位断言。
        Assert.Contains("class=\"report-band\" style=\"left:37.795px;top:75.591px;", html);
        Assert.Contains("class=\"report-component text-object\" style=\"left:7.559px;top:3.78px;", html);
        Assert.Contains("padding:2mm 3mm 4mm 1mm;", html); Assert.Contains("literal &amp; &lt;tag&gt;", html);
        Assert.True((await new PdfReportExporter().RenderAsync(context)).Content.Length > 500);
        Assert.True((await new PngReportExporter().RenderAsync(context)).Content.Length > 500);
    }

    /// <summary>HTML坐标修复也适用于普通布局，容器及子报表孩子仍是相对坐标，不重复扣除带原点。</summary>
    [Fact]
    public async Task HtmlNestedChildrenKeepTheirOwnLocalCoordinateSpace()
    {
        LayoutComponent Child() => new() { Bounds = new(1, 2, 3, 4), ComponentKind = "TextObject", Content = new TextLayoutContent { Text = "child" } };
        LayoutBand band = new() { Bounds = new(10, 20, 50, 60), Components =
        [
            new() { Bounds = new(12, 23, 10, 10), ComponentKind = "ContainerObject", Content = new ContainerLayoutContent { Components = [Child()] } },
            new() { Bounds = new(15, 24, 10, 10), ComponentKind = "SubreportObject", Content = new SubreportLayoutContent { ExpandedComponents = [Child()] } },
        ] };
        RenderContext context = new() { LayoutDocument = new() { Pages = [new() { Bands = [band] }] } };
        string html = Encoding.UTF8.GetString((await new HtmlReportRenderer().RenderAsync(context)).Content);
        Assert.Contains("container-object\" style=\"left:7.559px;top:11.339px;", html);
        Assert.Contains("subreport-object\" style=\"left:18.898px;top:15.118px;", html);
        Assert.Equal(2, html.Split("text-object\" style=\"left:3.78px;top:7.559px;", StringSplitOptions.None).Length - 1);
    }

    /// <summary>源带的复杂属性不能因只消费运行孩子而静默遗失。</summary>
    [Fact]
    public async Task RejectsComplexSourceBandProperties()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync("""
            <preparedreport><pages><p><b/></p></pages><sourcepages><ReportPage><DataBand Name="Rows"><Border/></DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.Rows"/></dictionary></preparedreport>
            """));
    }

    private static async Task<FpxPreparedLayoutDocument> ReadAsync(string xml)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(xml));
        return await new FpxPreparedLayoutReader().ReadAsync(stream);
    }
}
