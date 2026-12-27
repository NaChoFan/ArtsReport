using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>用真实ODS包限定条码实体底色的尺寸和层序，不把底色变成业务单元格或覆盖黑条。</summary>
public sealed class OdsBarcodeBackgroundTests
{
    private static readonly XNamespace Draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Style="urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Text="urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Table="urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    /// <summary>底色先铺满组件范围，随后才写原始黑条和说明；十六进制颜色大小写归一化。</summary>
    /// <param name="color">已准备底色。</param>
    /// <param name="expected">规范RGB。</param>
    [Theory]
    [InlineData("#FFFFFF","#FFFFFF")][InlineData("#ff0000","#FF0000")][InlineData("#0000ff","#0000FF")]
    public async Task SolidBackgroundPrecedesModulesAndCaption(string color,string expected)
    {
        LayoutComponent component=Component();component.Background=color;
        XDocument xml=await Export([component]); XElement group=xml.Descendants(Draw+"g").Single();var children=group.Elements().Where(e=>e.Name!=Svg+"title").ToArray();
        XElement background=children[0];Assert.Equal(Draw+"rect",background.Name);Bounds(background,5,6,60,20);
        Assert.Equal(expected,Props(xml,background).Attribute(Draw+"fill-color")?.Value);Assert.Equal("none",Props(xml,background).Attribute(Draw+"stroke")?.Value);
        Assert.Equal(4,children.Length);Bounds(children[1],5,6,20,20-14*25.4/72);Bounds(children[2],45,6,20,20-14*25.4/72);
        Assert.Equal(Draw+"frame",children[3].Name);Assert.Equal("AB",children[3].Descendants(Text+"p").Single().Value);
        Assert.All(children,child=>Assert.Null(child.Attribute(Draw+"z-index")));Assert.Null(component.Foreground);
    }

    /// <summary>矩阵留白、只有诊断和说明区占满对象时，底色仍为整个组件，不跟随模块缩小。</summary>
    /// <param name="variant">内容变体。</param>
    [Theory]
    [InlineData("matrix")][InlineData("diagnostic")][InlineData("short")]
    public async Task BackgroundCoversTheWholeObject(string variant)
    {
        LayoutComponent component=Component();component.Background="#EEEEEE";var barcode=(BarcodeLayoutContent)component.Content!;
        if(variant=="matrix") {barcode.MatrixSize=2;barcode.Modules=[true,false,false,true];}
        if(variant=="diagnostic") {barcode.Modules=[];barcode.DiagnosticMessage="准备诊断";}
        if(variant=="short") component.Bounds=new(5,6,60,1);
        XDocument xml=await Export([component]);XElement background=xml.Descendants(Draw+"g").Single().Elements(Draw+"rect").First();
        Bounds(background,5,6,60,variant=="short"?1:20);Assert.Equal("#EEEEEE",Props(xml,background).Attribute(Draw+"fill-color")?.Value);
        if(variant is "short" or "diagnostic") Assert.Single(xml.Descendants(Draw+"rect"));
    }

    /// <summary>无底色仍不生成假白底；默认透明留白及黑条几何保持。</summary>
    [Fact]
    public async Task UnspecifiedBackgroundKeepsTheOldTransparentWhitespace()
    {XDocument xml=await Export([Component()]);Assert.Equal(2,xml.Descendants(Draw+"rect").Count());}

    /// <summary>同底色跨表/不同前景复用，另一底色隔离；填色不污染业务格。</summary>
    [Fact]
    public async Task ColorsShareOnlyMatchingDrawingStylesAcrossSheets()
    {
        LayoutComponent first=Component();first.Background="#FFFFFF";LayoutComponent second=Component();second.Background="#ffffff";second.Foreground="#123456";
        LayoutComponent third=Component();third.Background="#FFFF00";XDocument xml=await Export([first],[second],[third]);
        var backgrounds=xml.Descendants(Draw+"g").Select(g=>g.Elements(Draw+"rect").First()).ToArray();
        Assert.Equal(backgrounds[0].Attribute(Draw+"style-name")!.Value,backgrounds[1].Attribute(Draw+"style-name")!.Value);
        Assert.NotEqual(backgrounds[0].Attribute(Draw+"style-name")!.Value,backgrounds[2].Attribute(Draw+"style-name")!.Value);
        Assert.Empty(xml.Descendants(Table+"table-cell").Descendants(Text+"p"));
    }

    /// <summary>底色alpha支持不扩张到透明前景/非法值和无效边框颜色；失败保持明确。</summary>
    /// <param name="variant">无效或尚未完成的组合。</param>
    [Theory]
    [InlineData("alpha")][InlineData("transparent")][InlineData("bad")][InlineData("empty")][InlineData("named")][InlineData("border")]
    public async Task UnsupportedColorsAndBordersRemainRejected(string variant)
    {
        LayoutComponent component=Component();component.Background=variant switch {"alpha"=>"#80FFFFFF","transparent"=>"#00FFFFFF","bad"=>"invalid","empty"=>"","named"=>"Blue",_=>"#FFFFFF"};
        if(variant is "alpha" or "transparent") component.Foreground=component.Background;
        if(variant=="border") {component.BorderLines=ReportBorderLines.Top;component.BorderColor="invalid-border";}
        await Assert.ThrowsAsync<ReportRenderingException>(()=>Export([component]));
    }

    /// <summary>容器偏移对底色和条纹相同，隐藏非法底色不参与导出。</summary>
    [Fact]
    public async Task ContainerAndHiddenBackgroundsFollowPreparedVisibility()
    {
        LayoutComponent component=Component();component.Background="#FFFFFF";LayoutComponent hidden=Component();hidden.Background="invalid";hidden.IsVisible=false;
        XDocument xml=await Export([new LayoutComponent {Bounds=new(10,20,100,100),Content=new ContainerLayoutContent {Components=[component,hidden]}}]);
        Bounds(xml.Descendants(Draw+"g").Single().Elements(Draw+"rect").First(),15,26,60,20);
    }

    /// <summary>创建说明与模块均有实际内容的合成组件。</summary>
    private static LayoutComponent Component()=>new() {Bounds=new(5,6,60,20),Content=new BarcodeLayoutContent {Modules=[true,false,true],ShowText=true,Value="AB"}};
    /// <summary>从正式默认服务读取实际content.xml；每个数组为独立输出页。</summary>
    private static async Task<XDocument> Export(params LayoutComponent[][] sheets)
    {
        ReportLayoutDocument layout=new();foreach(var sheet in sheets) layout.Pages.Add(new() {Width=180,Height=160,Bands=[new() {Components=sheet.ToList()}]});
        var result=await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() {Format=RenderFormat.Ods,LayoutDocument=layout});
        using ZipArchive zip=new(new MemoryStream(result.Content),ZipArchiveMode.Read);using Stream input=zip.GetEntry("content.xml")!.Open();return XDocument.Load(input);
    }
    /// <summary>读取对象实际引用样式，避免只查某个未用到的定义。</summary>
    private static XElement Props(XDocument xml,XElement element)=>xml.Descendants(Style+"style").Single(e=>e.Attribute(Style+"name")!.Value==element.Attribute(Draw+"style-name")!.Value).Element(Style+"graphic-properties")!;
    /// <summary>核对页面毫米并允许现有六位小数舍入。</summary>
    private static void Bounds(XElement element,double x,double y,double width,double height)
    {foreach(var pair in new[]{("x",x),("y",y),("width",width),("height",height)}) {string value=element.Attribute(Svg+pair.Item1)!.Value;Assert.EndsWith("mm",value);Assert.InRange(Math.Abs(double.Parse(value[..^2],CultureInfo.InvariantCulture)-pair.Item2),0,.000001);}}
}
