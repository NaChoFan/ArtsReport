using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>核对实际ODS条码的选择性边线、像素到毫米换算和向外墨迹的保守层序。</summary>
public sealed class OdsBarcodeBorderTests
{
    private static readonly XNamespace Draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Style="urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    /// <summary>全部16种四边掩码精确输出所选线，不使用会闭合的整框路径；边框在模块和说明之后。</summary>
    /// <param name="mask">低四位选择。</param>
    [Theory]
    [InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)][InlineData(5)][InlineData(6)][InlineData(7)]
    [InlineData(8)][InlineData(9)][InlineData(10)][InlineData(11)][InlineData(12)][InlineData(13)][InlineData(14)][InlineData(15)]
    public async Task EveryBorderMaskKeepsOpenSelectedEdges(int mask)
    {
        LayoutComponent component=Component();component.BorderLines=(ReportBorderLines)mask;component.BorderColor="#123456";component.BorderWidth=2;component.Background="#FFFFFF";
        XDocument xml=await Export([component]);XElement group=xml.Descendants(Draw+"g").Single();var lines=group.Elements(Draw+"line").ToArray();
        double[][] edges=[[5,6,5,26],[5,6,65,6],[65,6,65,26],[5,26,65,26]];
        var expected=edges.Where((_,index)=>(mask&(1<<index))!=0).ToArray();Assert.Equal(expected.Length,lines.Length);
        for(int index=0;index<lines.Length;index++)
        {
            Assert.Equal(expected[index],Coordinates(lines[index]));XElement props=Props(xml,lines[index]);
            Assert.Equal("solid",props.Attribute(Draw+"stroke")?.Value);Assert.Equal("none",props.Attribute(Draw+"fill")?.Value);
            Assert.Equal("#123456",props.Attribute(Svg+"stroke-color")?.Value);Assert.Equal("butt",props.Attribute(Svg+"stroke-linecap")?.Value);
            Assert.Equal("100%",props.Attribute(Svg+"stroke-opacity")?.Value);AssertClose(2*25.4/96,props.Attribute(Svg+"stroke-width")!.Value);
        }
        Assert.Equal(3,group.Elements(Draw+"rect").Count());Assert.Single(group.Elements(Draw+"frame"));
        Assert.All(group.Elements(),child=>Assert.Null(child.Attribute(Draw+"z-index")));
        if(lines.Length>0) Assert.Equal(lines,group.Elements().TakeLast(lines.Length));
    }

    /// <summary>普通边框宽度沿共享96dpi像素语义，非法宽度回退1像素，小数宽度不提升至1像素。</summary>
    /// <param name="pixels">最终布局像素线宽。</param>
    /// <param name="expectedPixels">规范后的像素线宽。</param>
    [Theory]
    [InlineData(0,1)][InlineData(-1,1)][InlineData(double.NaN,1)][InlineData(double.PositiveInfinity,1)][InlineData(.25,.25)][InlineData(2,2)]
    public async Task WidthUsesTheExistingPixelNormalization(double pixels,double expectedPixels)
    {
        LayoutComponent component=Component();component.BorderLines=ReportBorderLines.Left;component.BorderWidth=pixels;
        XDocument xml=await Export([component]);AssertClose(expectedPixels*25.4/96,Props(xml,xml.Descendants(Draw+"line").Single()).Attribute(Svg+"stroke-width")!.Value);
    }

    /// <summary>右边线的实际墨迹越过组件范围，后置文字落在该区域时仍须明确拒绝。</summary>
    [Fact]
    public async Task OutwardBorderInkRejectsLaterOverlappingNativeText()
    {
        LayoutComponent component=Component();component.BorderLines=ReportBorderLines.Right;component.BorderWidth=4;
        var error=await Assert.ThrowsAsync<ReportRenderingException>(()=>Export([component,TextAt(65.25)]));
        Assert.Contains("绘图之后存在重叠",error.Message);
    }

    /// <summary>只扩大所选边的墨迹占用，不给平端水平线或远离墨迹的文字虚构覆盖。</summary>
    /// <param name="topOnly">只选上边时端帽不向右延伸。</param>
    [Theory][InlineData(false)][InlineData(true)]
    public async Task TextOutsideActualBorderInkRemainsNative(bool topOnly)
    {
        LayoutComponent component=Component();component.BorderLines=topOnly?ReportBorderLines.Top:ReportBorderLines.Right;component.BorderWidth=4;
        XDocument xml=await Export([component,TextAt(topOnly?65:65.6)]);
        Assert.Single(xml.Descendants(Draw+"line"));Assert.Contains("相邻原生格",xml.ToString());
    }

    /// <summary>无边线时未使用的颜色/线宽不引入新的失败。</summary>
    [Fact]
    public async Task UnusedBorderPropertiesStayInactive()
    {
        LayoutComponent component=Component();component.BorderColor="invalid";component.BorderWidth=double.NaN;
        Assert.Empty((await Export([component])).Descendants(Draw+"line"));
    }

    /// <summary>未知掩码、不可表达精度与无效颜色明确失败；alpha组合不能绕过未知标志校验。</summary>
    /// <param name="variant">无效输入。</param>
    [Theory][InlineData("unknown")][InlineData("negative")][InlineData("alpha")][InlineData("bad")][InlineData("named")][InlineData("tiny")]
    public async Task InvalidBordersAreRejected(string variant)
    {
        LayoutComponent component=Component();component.BorderLines=ReportBorderLines.Left;
        switch(variant)
        {
            case "unknown":component.BorderLines=(ReportBorderLines)17;break;
            case "negative":component.BorderLines=(ReportBorderLines)(-1);break;
            case "alpha":component.BorderColor="#80000000";component.BorderLines=(ReportBorderLines)17;break;
            case "bad":component.BorderColor="invalid";break;
            case "named":component.BorderColor="Blue";break;
            case "tiny":component.BorderWidth=1e-8;break;
        }
        await Assert.ThrowsAsync<ReportRenderingException>(()=>Export([component]));
    }

    /// <summary>容器偏移作用于边线，隐藏非法边框不参与规划。</summary>
    [Fact]
    public async Task ContainerAndHiddenBordersKeepPreparedCoordinates()
    {
        LayoutComponent visible=Component();visible.BorderLines=ReportBorderLines.Left;
        LayoutComponent hidden=Component();hidden.BorderLines=(ReportBorderLines)16;hidden.IsVisible=false;
        XDocument xml=await Export([new LayoutComponent {Bounds=new(10,20,100,100),Content=new ContainerLayoutContent {Components=[visible,hidden]}}]);
        Assert.Equal(new double[]{15,26,15,46},Coordinates(xml.Descendants(Draw+"line").Single()));
    }

    /// <summary>跨表相同线色/线宽复用，不同前景不分裂边框样式。</summary>
    [Fact]
    public async Task BorderStylesAreSharedAcrossSheetsAndForegrounds()
    {
        LayoutComponent first=Component();first.BorderLines=ReportBorderLines.Left;LayoutComponent second=Component();second.BorderLines=ReportBorderLines.Bottom;second.Foreground="#AA0000";
        XDocument xml=await Export([first],[second]);Assert.Single(xml.Descendants(Draw+"line").Select(e=>e.Attribute(Draw+"style-name")!.Value).Distinct());
    }

    /// <summary>创建有说明和空白模块的冻结条码。</summary>
    private static LayoutComponent Component()=>new() {Bounds=new(5,6,60,20),Content=new BarcodeLayoutContent {Modules=[true,false,true],ShowText=true,Value="AB"}};
    /// <summary>在原条码右侧放原生文字。</summary>
    private static LayoutComponent TextAt(double left)=>new() {Bounds=new(left,6,10,20),Content=new TextLayoutContent {Text="相邻原生格"}};
    /// <summary>通过默认服务读取真实ODS内容；每组组件是独立工作表。</summary>
    private static async Task<XDocument> Export(params LayoutComponent[][] sheets)
    {
        ReportLayoutDocument layout=new();foreach(var sheet in sheets)layout.Pages.Add(new() {Width=180,Height=160,Bands=[new() {Components=sheet.ToList()}]});
        var result=await ReportRenderServiceFactory.CreateDefault().RenderAsync(new() {Format=RenderFormat.Ods,LayoutDocument=layout});
        using ZipArchive zip=new(new MemoryStream(result.Content),ZipArchiveMode.Read);using Stream input=zip.GetEntry("content.xml")!.Open();return XDocument.Load(input);
    }
    /// <summary>按实际引用读取图形样式。</summary>
    private static XElement Props(XDocument xml,XElement element)=>xml.Descendants(Style+"style").Single(e=>e.Attribute(Style+"name")!.Value==element.Attribute(Draw+"style-name")!.Value).Element(Style+"graphic-properties")!;
    /// <summary>按固定顺序返回毫米端点。</summary>
    private static double[] Coordinates(XElement element)=>new[]{"x1","y1","x2","y2"}.Select(key=>double.Parse(element.Attribute(Svg+key)!.Value[..^2],CultureInfo.InvariantCulture)).ToArray();
    /// <summary>允许已有六位毫米舍入误差。</summary>
    private static void AssertClose(double value,string actual){Assert.EndsWith("mm",actual);Assert.InRange(Math.Abs(value-double.Parse(actual[..^2],CultureInfo.InvariantCulture)),0,.000001);}
}
