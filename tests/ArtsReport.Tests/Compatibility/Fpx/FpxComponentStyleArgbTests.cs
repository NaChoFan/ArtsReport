using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>只验证本产品组件背景/边框ARGB快照协议，不以产品扩展冒称原生商业FPX颜色编码。</summary>
public sealed class FpxComponentStyleArgbTests
{
    /// <summary>ARGB使用新自有版本及明确元数据，RGB原生字段仅作投影；原值和冻结模块往返不丢失。</summary>
    /// <param name="alpha">背景alpha，边框使用其补值。</param>
    /// <param name="compress">是否Gzip。</param>
    [Theory]
    [InlineData(0,false)][InlineData(0,true)][InlineData(1,false)][InlineData(1,true)][InlineData(127,false)][InlineData(127,true)]
    [InlineData(128,false)][InlineData(128,true)][InlineData(254,false)][InlineData(254,true)][InlineData(255,false)][InlineData(255,true)]
    public async Task ComponentArgbRoundTripsThroughOwnedVersionThree(int alpha,bool compress)
    {
        LayoutComponent component=Component();component.Background=$"#{alpha:X2}123456";component.BorderColor=$"#{255-alpha:X2}56789A";
        byte[] bytes=await Write(component,compress);XDocument xml=Xml(bytes,compress);Assert.Equal("3",xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);
        XElement element=Visual(xml);Assert.Equal("#123456",element.Attribute("Fill")?.Value);Assert.Equal("#56789A",element.Attribute("Border.Color")?.Value);
        Assert.Equal(component.Background,element.Attribute("ArtsReport.Background")?.Value);Assert.Equal(component.BorderColor,element.Attribute("ArtsReport.BorderColor")?.Value);
        using MemoryStream input=new(bytes);var restored=await new FpxPreparedLayoutReader().ReadAsync(input);LayoutComponent actual=restored.Layout.Pages.Single().Bands.Single().Components.Single();
        Assert.Equal(component.Background,actual.Background);Assert.Equal(component.BorderColor,actual.BorderColor);Assert.Equal(ReportBorderLines.Right,actual.BorderLines);
        Assert.Null(actual.Foreground);Assert.Equal(new[]{true,false,true},((BarcodeLayoutContent)actual.Content!).Modules);Assert.Equal(new double[]{1,2,1},((BarcodeLayoutContent)actual.Content!).ModuleWidths);
        Assert.Equal($"#{alpha:X2}123456",component.Background);Assert.Equal($"#{255-alpha:X2}56789A",component.BorderColor);Assert.True(input.CanRead);
    }

    /// <summary>普通文字也复用组件协议，不能只让条码保存成功而使同页文字背景丢alpha。</summary>
    /// <param name="alpha">背景alpha。</param>
    [Theory][InlineData(0)][InlineData(128)]
    public async Task TextComponentUsesTheSameOwnedColorProtocol(int alpha)
    {
        LayoutComponent component=Component();component.ComponentKind=nameof(TextObject);component.Content=new TextLayoutContent{Text="颜色快照",PreserveText=true};
        component.Background=$"#{alpha:X2}123456";component.BorderColor="#4056789A";
        using MemoryStream stream=new(await Write(component));var loaded=await new FpxPreparedLayoutReader().ReadAsync(stream);LayoutComponent actual=loaded.Layout.Pages.Single().Bands.Single().Components.Single();
        Assert.Equal(component.Background,actual.Background);Assert.Equal(component.BorderColor,actual.BorderColor);Assert.Equal("颜色快照",((TextLayoutContent)actual.Content!).Text);
    }

    /// <summary>已有RGB结果保持版本2，不写入新的ARGB协议标志。</summary>
    /// <param name="compress">压缩选择。</param>
    [Theory][InlineData(false)][InlineData(true)]
    public async Task ExistingRgbSnapshotStaysAtVersionTwo(bool compress)
    {
        LayoutComponent component=Component();byte[] bytes=await Write(component,compress);XDocument xml=Xml(bytes,compress);
        Assert.Equal("2",xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);Assert.Equal("#112233",Visual(xml).Attribute("Fill")?.Value);
        using MemoryStream stream=new(bytes);var restored=await new FpxPreparedLayoutReader().ReadAsync(stream);Assert.Equal("#112233",restored.Layout.Pages.Single().Bands.Single().Components.Single().Background);
    }

    /// <summary>旧版本或未声明版本不能夹带ARGB自有元数据，避免对既有输入静默扩义。</summary>
    /// <param name="version">旧版或none。</param>
    [Theory][InlineData("none")][InlineData("1")][InlineData("2")]
    public async Task ArgbMetadataRequiresTheExplicitNewVersion(string version)
    {
        XDocument xml=Xml(await Write(Component()),false);xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion",version=="none"?null:version);
        Visual(xml).SetAttributeValue("ArtsReport.Background","#80123456");await Reject(xml);
    }

    /// <summary>新自有版本不能让原生Fill/Border.Color/TextFill的未核验八位颜色写法变成商业格式支持。</summary>
    /// <param name="field">原生字段。</param>
    [Theory][InlineData("Fill")][InlineData("Border.Color")][InlineData("TextFill")]
    public async Task NativeEightDigitColorsRemainRejected(string field)
    {
        XDocument xml=Xml(await Write(Component()),false);xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion","3");Visual(xml).SetAttributeValue(field,"#80123456");await Reject(xml);
    }

    /// <summary>非法ARGB在完整自检阶段失败，不能先覆盖宿主流。</summary>
    /// <param name="color">非法颜色。</param>
    [Theory][InlineData("#8012345G")][InlineData("#123456789")]
    public async Task InvalidColorsDoNotTouchTheHostStream(string color)
    {
        LayoutComponent component=Component();component.Background=color;using MemoryStream stream=new();stream.WriteByte(42);
        await Assert.ThrowsAsync<InvalidDataException>(()=>new FpxPreparedLayoutWriter().WriteAsync(stream,Layout(component),"颜色快照"));
        Assert.Equal(new byte[]{42},stream.ToArray());Assert.True(stream.CanWrite);Assert.Equal(color,component.Background);
    }

    /// <summary>前景ARGB必须显式升级到v5；旧组件颜色版本3仍不能夹带新元数据。</summary>
    [Fact]
    public async Task ForegroundArgbRequiresNewProtocolVersion()
    {
        LayoutComponent component=Component();component.Foreground="#80123456";
        XDocument xml=Xml(await Write(component),false);
        Assert.Equal("5",xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);
        Assert.Equal("#80123456",Visual(xml).Attribute("ArtsReport.Foreground")?.Value);
        xml.Root.SetAttributeValue("ArtsReport.SnapshotVersion","3");await Reject(xml);
    }

    /// <summary>旧签名的正式门面保存/加载处理ARGB，保留准备缓存和后续ODS效果。</summary>
    /// <param name="alpha">背景alpha。</param>
    [Theory][InlineData(0)][InlineData(128)]
    public async Task FacadeSaveAndLoadKeepOwnedArgbAndOdsExport(int alpha)
    {
        using Report report=new();await report.LoadContentAsync($$"""
            {"name":"ARGB归档","pages":[{"bands":[{"kind":"ReportTitle","height":30,"components":[{"$type":"barcode","name":"Code","width":60,"height":20,"value":"AB","background":"#{{alpha:X2}}123456","borderLines":"Right","borderColor":"#4056789A"}]}]}]}
            ""","argb.json");
        await report.PrepareAsync();var before=report.PreparedPages;using MemoryStream saved=new();await report.SavePreparedAsync(saved);Assert.Same(before,report.PreparedPages);
        saved.Position=0;using Report loaded=new();await loaded.LoadPreparedAsync(saved);var restored=loaded.PreparedPages!;
        LayoutComponent component=restored.Pages.Single().Bands.SelectMany(b=>b.Components).Single(c=>c.Content is BarcodeLayoutContent);
        Assert.Equal($"#{alpha:X2}123456",component.Background);Assert.Equal("#4056789A",component.BorderColor);
        using MemoryStream ods=new();await loaded.ExportAsync(RenderFormat.Ods,ods);Assert.Same(restored,loaded.PreparedPages);Assert.NotEmpty(ods.ToArray());Assert.True(saved.CanRead);
    }

    /// <summary>创建有明确普通边框、RGB默认值及冻结权重的合成组件。</summary>
    private static LayoutComponent Component()=>new(){ComponentKind=nameof(BarcodeObject),SourceName="Code",Bounds=new(5,6,60,20),Background="#112233",BorderColor="#445566",BorderLines=ReportBorderLines.Right,
        Content=new BarcodeLayoutContent{Kind=BarcodeKind.Code128,Value="AB",ShowText=true,Modules=[true,false,true],ModuleWidths=[1,2,1]}};
    /// <summary>构造单页准备布局，避免依赖数据库或重新编码模块。</summary>
    private static ReportLayoutDocument Layout(LayoutComponent component)=>new(){Pages=[new(){Width=180,Height=160,Bands=[new(){Components=[component]}]}]};
    /// <summary>调用保持原签名的公开写出器。</summary>
    private static async Task<byte[]> Write(LayoutComponent component,bool compress=false)
    {using MemoryStream stream=new();await new FpxPreparedLayoutWriter().WriteAsync(stream,Layout(component),"颜色快照",new(){Compress=compress},CancellationToken.None);return stream.ToArray();}
    /// <summary>解码测试实际输出的XML或Gzip，不依赖产品颜色恢复方法。</summary>
    private static XDocument Xml(byte[] bytes,bool compress)
    {using MemoryStream stream=new(bytes);if(!compress)return XDocument.Load(stream);using GZipStream gzip=new(stream,CompressionMode.Decompress);return XDocument.Load(gzip);}
    /// <summary>只选择含自有组件边框元数据的真实视觉节点。</summary>
    private static XElement Visual(XDocument xml)=>xml.Descendants().Single(e=>e.Attribute("ArtsReport.BorderColor") is not null);
    /// <summary>经严格公开读出器验证不支持的输入仍明确失败。</summary>
    private static async Task Reject(XDocument xml)
    {using MemoryStream stream=new(Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting)));await Assert.ThrowsAsync<InvalidDataException>(()=>new FpxPreparedLayoutReader().ReadAsync(stream));}
}
