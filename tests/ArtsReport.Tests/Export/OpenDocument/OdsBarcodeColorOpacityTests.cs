using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>核对条码底色/边线各自的原生alpha；不将填色透明度误用于文字或图片。</summary>
public sealed class OdsBarcodeColorOpacityTests
{
    private static readonly XNamespace Draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Style="urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";

    /// <summary>六个alpha边界使用填色opacity，零alpha也保留RGB和原生底色节点。</summary>
    /// <param name="alpha">ARGB首字节。</param>
    [Theory][InlineData(0)][InlineData(1)][InlineData(127)][InlineData(128)][InlineData(254)][InlineData(255)]
    public async Task BackgroundUsesItsOwnFillOpacity(int alpha)
    {
        LayoutComponent component=Component();component.Background=$"#{alpha:X2}123456";
        XDocument xml=await Export([component]);var rectangles=xml.Descendants(Draw+"rect").ToArray();Assert.Equal(3,rectangles.Length);
        XElement fill=Props(xml,rectangles[0]);Assert.Equal("#123456",fill.Attribute(Draw+"fill-color")?.Value);Opacity(fill.Attribute(Draw+"opacity")?.Value??"100%",alpha);
        Assert.Null(fill.Attribute(Svg+"stroke-opacity"));Assert.All(rectangles.Skip(1),bar=>Opacity(Props(xml,bar).Attribute(Draw+"opacity")?.Value??"100%",255));
    }

    /// <summary>边线使用stroke-opacity，不使用填色opacity；零alpha仍保留可编辑边线。</summary>
    /// <param name="alpha">ARGB首字节。</param>
    [Theory][InlineData(0)][InlineData(1)][InlineData(127)][InlineData(128)][InlineData(254)][InlineData(255)]
    public async Task BorderUsesItsOwnStrokeOpacity(int alpha)
    {
        LayoutComponent component=Component();component.BorderLines=ReportBorderLines.Right;component.BorderColor=$"#{alpha:X2}56789A";
        XDocument xml=await Export([component]);XElement stroke=Props(xml,xml.Descendants(Draw+"line").Single());
        Assert.Equal("#56789A",stroke.Attribute(Svg+"stroke-color")?.Value);Opacity(stroke.Attribute(Svg+"stroke-opacity")!.Value,alpha);Assert.Null(stroke.Attribute(Draw+"opacity"));
    }

    /// <summary>背景、边线、模块和文字各自保留颜色/不透明度，不让一种样式污染另一种。</summary>
    [Fact]
    public async Task BackgroundAndBorderDoNotFadeModulesOrCaption()
    {
        LayoutComponent component=Component();component.Background="#80123456";component.BorderLines=ReportBorderLines.All;component.BorderColor="#4056789A";component.Foreground="#ABCDEF";
        XDocument xml=await Export([component]);var rectangles=xml.Descendants(Draw+"rect").ToArray();Opacity(Props(xml,rectangles[0]).Attribute(Draw+"opacity")!.Value,128);
        Assert.All(rectangles.Skip(1),bar=>{Assert.Equal("#ABCDEF",Props(xml,bar).Attribute(Draw+"fill-color")?.Value);Opacity(Props(xml,bar).Attribute(Draw+"opacity")?.Value??"100%",255);});
        Assert.All(xml.Descendants(Draw+"line"),line=>Opacity(Props(xml,line).Attribute(Svg+"stroke-opacity")!.Value,64));
        XElement frame=xml.Descendants(Draw+"frame").Single();XElement style=StyleFor(xml,frame);Assert.Equal("#ABCDEF",style.Element(Style+"text-properties")?.Attribute(Fo+"color")?.Value);
        Assert.Null(style.Element(Style+"graphic-properties")?.Attribute(Draw+"opacity"));
    }

    /// <summary>全透明边框保留节点但不扩大可见墨迹；后置框外原生文字无需拒绝。</summary>
    [Fact]
    public async Task TransparentBorderHasNoOutwardInkButKeepsItsNode()
    {
        LayoutComponent component=Component();component.BorderLines=ReportBorderLines.Right;component.BorderWidth=4;component.BorderColor="#0056789A";
        XDocument xml=await Export([component,AdjacentText()]);Assert.Single(xml.Descendants(Draw+"line"));Assert.Contains("框外原生文字",xml.ToString());
    }

    /// <summary>任何非零alpha仍有墨迹，不能因为透明度很低就让粗边线盖住后置原生格。</summary>
    /// <param name="alpha">可见alpha。</param>
    [Theory][InlineData(1)][InlineData(128)][InlineData(255)]
    public async Task NonzeroBorderOpacityStillParticipatesInOverlap(int alpha)
    {
        LayoutComponent component=Component();component.BorderLines=ReportBorderLines.Right;component.BorderWidth=4;component.BorderColor=$"#{alpha:X2}56789A";
        var error=await Assert.ThrowsAsync<ReportRenderingException>(()=>Export([component,AdjacentText()]));Assert.Contains("绘图之后存在重叠",error.Message);
    }

    /// <summary>同RGBA规范化后跨表复用；同RGB不同alpha的定义隔离。</summary>
    [Fact]
    public async Task StylesShareOnlyMatchingRgbaValues()
    {
        LayoutComponent first=Component();first.Background="#801234AB";LayoutComponent second=Component();second.Background="#801234ab";LayoutComponent third=Component();third.Background="#401234AB";
        XDocument xml=await Export([first],[second],[third]);var fills=xml.Descendants(Draw+"g").Select(g=>g.Elements(Draw+"rect").First()).Select(e=>e.Attribute(Draw+"style-name")!.Value).ToArray();
        Assert.Equal(fills[0],fills[1]);Assert.NotEqual(fills[0],fills[2]);
    }

    /// <summary>非法/空/名称颜色不因支持alpha而绕过解析。</summary>
    /// <param name="color">不接受的颜色。</param>
    [Theory][InlineData("invalid")][InlineData("")][InlineData("Blue")]
    public async Task InvalidBackgroundsRemainRejected(string color)
    {LayoutComponent component=Component();component.Background=color;await Assert.ThrowsAsync<ReportRenderingException>(()=>Export([component]));}

    /// <summary>条码前景涉及说明文字，当前仍拒绝非不透明前景，不以填色透明度冒称文字alpha完成。</summary>
    /// <param name="alpha">非不透明前景alpha。</param>
    [Theory][InlineData(0)][InlineData(1)][InlineData(128)]
    public async Task NonOpaqueModuleAndCaptionForegroundIsStillRejected(int alpha)
    {LayoutComponent component=Component();component.Foreground=$"#{alpha:X2}123456";await Assert.ThrowsAsync<ReportRenderingException>(()=>Export([component]));}

    /// <summary>JSON正式Prepare/Export链路保留alpha和缓存；此结果不意味着FPX已支持ARGB颜色。</summary>
    /// <param name="alpha">背景alpha。</param>
    [Theory][InlineData(0)][InlineData(128)]
    public async Task JsonTemplatePrepareAndFacadeExportKeepAlpha(int alpha)
    {
        using Report report=new();await report.LoadContentAsync($$"""
            {"name":"条码alpha","pages":[{"bands":[{"kind":"ReportTitle","height":30,"components":[{"$type":"barcode","name":"Code","left":5,"top":6,"width":60,"height":20,"value":"AB","background":"#{{alpha:X2}}123456","borderLines":"Right","borderColor":"#4056789A","borderWidth":2}]}]}]}
            ""","alpha.json");
        await report.PrepareAsync();var snapshot=report.PreparedPages;using MemoryStream output=new();await report.ExportAsync(RenderFormat.Ods,output);Assert.Same(snapshot,report.PreparedPages);
        XDocument xml=Read(output.ToArray());Opacity(Props(xml,xml.Descendants(Draw+"g").Single().Elements(Draw+"rect").First()).Attribute(Draw+"opacity")!.Value,alpha);
        Opacity(Props(xml,xml.Descendants(Draw+"line").Single()).Attribute(Svg+"stroke-opacity")!.Value,64);
    }

    /// <summary>创建冻结模块和说明的合成组件。</summary>
    private static LayoutComponent Component()=>new(){Bounds=new(5,6,60,20),Content=new BarcodeLayoutContent{Modules=[true,false,true],ShowText=true,Value="AB"}};
    /// <summary>位于右边线向外墨迹范围的后置原生文字。</summary>
    private static LayoutComponent AdjacentText()=>new(){Bounds=new(65.25,6,10,20),Content=new TextLayoutContent{Text="框外原生文字"}};
    /// <summary>默认正式渲染入口，数组分别作为工作表。</summary>
    private static async Task<XDocument> Export(params LayoutComponent[][] sheets)
    {
        ReportLayoutDocument layout=new();foreach(var sheet in sheets)layout.Pages.Add(new(){Width=180,Height=160,Bands=[new(){Components=sheet.ToList()}]});
        var result=await ReportRenderServiceFactory.CreateDefault().RenderAsync(new(){Format=RenderFormat.Ods,LayoutDocument=layout});return Read(result.Content);
    }
    /// <summary>只读提取实际包内容。</summary>
    private static XDocument Read(byte[] bytes){using ZipArchive zip=new(new MemoryStream(bytes),ZipArchiveMode.Read);using Stream input=zip.GetEntry("content.xml")!.Open();return XDocument.Load(input);}
    /// <summary>读取实际对象的图形样式属性。</summary>
    private static XElement Props(XDocument xml,XElement element)=>StyleFor(xml,element).Element(Style+"graphic-properties")!;
    /// <summary>沿对象实际引用找样式。</summary>
    private static XElement StyleFor(XDocument xml,XElement element)=>xml.Descendants(Style+"style").Single(e=>e.Attribute(Style+"name")!.Value==element.Attribute(Draw+"style-name")!.Value);
    /// <summary>按alpha字节独立换算百分比并允许既有六位百分比精度。</summary>
    private static void Opacity(string actual,int alpha){Assert.EndsWith("%",actual);Assert.InRange(Math.Abs(double.Parse(actual[..^1],CultureInfo.InvariantCulture)-alpha/255d*100),0,.000001);}
}
