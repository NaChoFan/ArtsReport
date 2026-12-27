using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>核对自有快照v4的形状/线条专用ARGB，与旧RGB/v3及原生严格颜色规则分开。</summary>
public sealed class FpxPrimitiveColorArgbTests
{
    /// <summary>三种专用颜色、六档alpha和XML/Gzip均需保存完整ARGB，不复用普通组件边框元数据。</summary>
    /// <returns>字段、alpha字节、压缩开关的有限组合。</returns>
    public static IEnumerable<object[]> Colors()
    {
        foreach (string field in new[] { "shapeStroke", "shapeFill", "line" })
            foreach (int alpha in new[] { 0, 1, 127, 128, 254, 255 })
                foreach (bool compress in new[] { false, true }) yield return [field, alpha, compress];
    }

    /// <summary>专用ARGB原生字段仅投影RGB，元数据明确版本4，恢复完整值且不修改源对象。</summary>
    /// <param name="field">专用色角色。</param><param name="alpha">原始alpha字节。</param><param name="compress">XML或Gzip。</param>
    [Theory][MemberData(nameof(Colors))]
    public async Task DedicatedArgbUsesExplicitVersionFourAndRoundTrips(string field, int alpha, bool compress)
    {
        LayoutComponent component = Component(field); string color = $"#{alpha:X2}112233"; Set(component, field, color);
        byte[] bytes = await Write(component, compress); XDocument xml = Xml(bytes, compress); XElement visual = Visual(xml);
        Assert.Equal("4", xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);
        Assert.Equal("#112233", visual.Attribute(Native(field))?.Value); Assert.Equal(color, visual.Attribute(Owned(field))?.Value);
        LayoutComponent restored = await Read(bytes); Assert.Equal(color, Get(restored, field)); Assert.Equal(color, Get(component, field));
        Assert.Equal("#776655", restored.Background); Assert.Equal("#AABBCC", restored.BorderColor);
    }

    /// <summary>未使用专用ARGB的RGB默认继续版本2，不新增颜色元数据。</summary>
    /// <param name="line">线条或形状。</param><param name="compress">XML或Gzip。</param>
    [Theory][InlineData(false, false)][InlineData(false, true)][InlineData(true, false)][InlineData(true, true)]
    public async Task RgbSnapshotsRetainVersionTwo(bool line, bool compress)
    {
        byte[] bytes = await Write(Component(line ? "line" : "shapeStroke"), compress); XDocument xml = Xml(bytes, compress);
        Assert.Equal("2", xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);
        Assert.DoesNotContain(Visual(xml).Attributes(), a => a.Name.LocalName is "ArtsReport.ShapeStrokeColor" or "ArtsReport.ShapeFillColor" or "ArtsReport.LineColor");
        Assert.Equal("#112233", Get(await Read(bytes), line ? "line" : "shapeStroke"));
    }

    /// <summary>组件背景/边框与两种专用色同时带alpha时全部独立恢复，版本4包含既有v3语义。</summary>
    [Fact]
    public async Task ComponentAndBothShapeColorsAreIndependent()
    {
        LayoutComponent component = Component("shapeStroke"); component.Background = "#80776655"; component.BorderColor = "#40AABBCC";
        Set(component, "shapeStroke", "#20112233"); Set(component, "shapeFill", "#00445566");
        byte[] bytes = await Write(component); XElement element = Visual(Xml(bytes));
        Assert.Equal("#112233", element.Attribute("Border.Color")?.Value); Assert.Equal("#445566", element.Attribute("Fill")?.Value);
        LayoutComponent restored = await Read(bytes); Assert.Equal(component.Background, restored.Background); Assert.Equal(component.BorderColor, restored.BorderColor);
        Assert.Equal("#20112233", Get(restored, "shapeStroke")); Assert.Equal("#00445566", Get(restored, "shapeFill"));
    }

    /// <summary>专用自有颜色沿已有明确八位十六进制规则归一大小写和空格，原模型字符串不被改写。</summary>
    [Fact]
    public async Task OwnedColorNormalizationKeepsTheSourceUntouched()
    {
        LayoutComponent component = Component("line"); Set(component, "line", "  #8011aAbB  ");
        byte[] bytes = await Write(component); Assert.Equal("#8011AABB", Get(await Read(bytes), "line")); Assert.Equal("  #8011aAbB  ", Get(component, "line"));
    }

    /// <summary>旧版本和无版本不能夹带新专用属性，避免旧协议悄悄接受新语义。</summary>
    /// <param name="version">旧版本或none。</param>
    [Theory][InlineData("none")][InlineData("1")][InlineData("2")][InlineData("3")]
    public async Task PrimitiveMetadataRequiresVersionFour(string version)
    {
        XDocument xml = Xml(await Write(Component("shapeStroke"))); xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion", version == "none" ? null : version);
        Visual(xml).SetAttributeValue(Owned("shapeStroke"), "#80112233"); await Reject(xml);
    }

    /// <summary>新属性只能使用明确ARGB，不能让无效值、RGB或表达式变成静默默认色。</summary>
    /// <param name="value">非法专用颜色元数据。</param>
    [Theory][InlineData("bad")][InlineData("#801122GG")][InlineData("#112233")][InlineData("")][InlineData("[field]")]
    public async Task InvalidOwnedColorsFail(string value)
    {
        XDocument xml = await RgbVersionFour("shapeStroke"); Visual(xml).SetAttributeValue(Owned("shapeStroke"), value); await Reject(xml);
    }

    /// <summary>专用元数据和原生RGB投影不一致时拒绝，不能用元数据掩盖另一种原生色。</summary>
    /// <param name="field">颜色角色。</param>
    [Theory][InlineData("shapeStroke")][InlineData("shapeFill")][InlineData("line")]
    public async Task MismatchedNativeProjectionFails(string field)
    {
        XDocument xml = await RgbVersionFour(field); XElement visual = Visual(xml); visual.SetAttributeValue(Owned(field), "#80112233"); visual.SetAttributeValue(Native(field), "#778899"); await Reject(xml);
    }

    /// <summary>缺失原生投影不能借默认黑色通过自有属性校验。</summary>
    /// <param name="field">颜色角色。</param>
    [Theory][InlineData("shapeStroke")][InlineData("shapeFill")][InlineData("line")]
    public async Task MissingNativeProjectionFails(string field)
    {
        XDocument xml = await RgbVersionFour(field); XElement visual = Visual(xml); visual.SetAttributeValue(Owned(field), "#80000000"); visual.Attribute(Native(field))!.Remove(); await Reject(xml);
    }

    /// <summary>属性只能用于对应的形状/线条种类，不能普遍放进组件白名单。</summary>
    /// <param name="line">当前节点种类。</param>
    [Theory][InlineData(false)][InlineData(true)]
    public async Task WrongComponentKindStillRejectsOwnedAttributes(bool line)
    {
        XDocument xml = await RgbVersionFour(line ? "line" : "shapeStroke"); Visual(xml).SetAttributeValue(Owned(line ? "shapeStroke" : "line"), "#80112233"); await Reject(xml);
    }

    /// <summary>v4仍不解释原生八位颜色，先执行原RGB验证，再恢复自有属性。</summary>
    /// <param name="field">原生颜色角色。</param>
    [Theory][InlineData("shapeStroke")][InlineData("shapeFill")][InlineData("line")]
    public async Task NativeEightDigitValuesRemainRejected(string field)
    {
        XDocument xml = await RgbVersionFour(field); Visual(xml).SetAttributeValue(Native(field), "#80112233"); Visual(xml).SetAttributeValue(Owned(field), "#80112233"); await Reject(xml);
    }

    /// <summary>构造普通外观与专用颜色不同的冻结组件，防止字段角色串用。</summary>
    /// <param name="field">需要的专用种类。</param><returns>独立组件。</returns>
    private static LayoutComponent Component(string field) => new() { ComponentKind = field == "line" ? nameof(LineObject) : nameof(ShapeObject), SourceName="Color",
        Bounds=new(5,6,40,20), Background="#776655", BorderColor="#AABBCC", BorderLines=ReportBorderLines.Right,
        Content=field == "line" ? new LineLayoutContent { Color="#112233", StrokeWidth=2 } : new ShapeLayoutContent { StrokeColor="#112233", FillColor="#445566", StrokeWidth=2 } };
    /// <summary>设置夹具专用色，不改变普通组件边框。</summary>
    /// <param name="component">本例独立组件。</param><param name="field">受控专用角色。</param><param name="value">测试输入色。</param>
    private static void Set(LayoutComponent component, string field, string value) { if (field == "line") ((LineLayoutContent)component.Content!).Color=value; else if (field == "shapeFill") ((ShapeLayoutContent)component.Content!).FillColor=value; else ((ShapeLayoutContent)component.Content!).StrokeColor=value; }
    /// <summary>读取所选专用颜色。</summary>
    /// <param name="component">已知种类的组件。</param><param name="field">受控角色。</param><returns>可能为null的填色或专用笔画。</returns>
    private static string? Get(LayoutComponent component, string field) => field == "line" ? ((LineLayoutContent)component.Content!).Color : field == "shapeFill" ? ((ShapeLayoutContent)component.Content!).FillColor : ((ShapeLayoutContent)component.Content!).StrokeColor;
    /// <summary>元数据角色名集中映射，期望不调用产品内部函数。</summary>
    /// <param name="field">夹具角色。</param><returns>规范期望的属性名。</returns>
    private static string Owned(string field) => field switch { "shapeStroke"=>"ArtsReport.ShapeStrokeColor", "shapeFill"=>"ArtsReport.ShapeFillColor", _=>"ArtsReport.LineColor" };
    /// <summary>对应的原生RGB字段。</summary>
    /// <param name="field">夹具角色。</param><returns>原生字段名。</returns>
    private static string Native(string field) => field == "shapeFill" ? "Fill" : "Border.Color";
    /// <summary>经现有公开写出器实际输出XML/Gzip。</summary>
    /// <param name="component">被冻结的合成组件。</param><param name="compress">是否Gzip。</param><returns>完整自有准备文件字节。</returns>
    private static async Task<byte[]> Write(LayoutComponent component, bool compress=false)
    { using MemoryStream stream=new(); await new FpxPreparedLayoutWriter().WriteAsync(stream,new(){Pages=[new(){Width=180,Height=160,Bands=[new(){Components=[component]}]}]},"专用颜色",new(){Compress=compress},CancellationToken.None); return stream.ToArray(); }
    /// <summary>公开恢复入口读取真实输出。</summary>
    /// <param name="bytes">XML或Gzip实际产物。</param><returns>唯一恢复组件。</returns>
    private static async Task<LayoutComponent> Read(byte[] bytes) { using MemoryStream stream=new(bytes); return (await new FpxPreparedLayoutReader().ReadAsync(stream)).Layout.Pages.Single().Bands.Single().Components.Single(); }
    /// <summary>独立解码实际XML或Gzip。</summary>
    /// <param name="bytes">完整产物。</param><param name="compress">独立选择解压路径。</param><returns>供属性断言的XML。</returns>
    private static XDocument Xml(byte[] bytes, bool compress=false) { using MemoryStream stream=new(bytes); if (!compress) return XDocument.Load(stream); using GZipStream gzip=new(stream,CompressionMode.Decompress); return XDocument.Load(gzip); }
    /// <summary>选择夹具唯一带自有外观的节点。</summary>
    /// <param name="xml">完整快照。</param><returns>唯一视觉节点。</returns>
    private static XElement Visual(XDocument xml) => xml.Descendants().Single(e=>e.Attribute("ArtsReport.BorderColor") is not null);
    /// <summary>用旧写出器产生合法RGB基底后，仅提升声明以构造负例。</summary>
    /// <param name="field">决定组件类型的角色。</param><returns>可独立修改的版本4声明基底。</returns>
    private static async Task<XDocument> RgbVersionFour(string field) { XDocument xml=Xml(await Write(Component(field))); xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion","4"); return xml; }
    /// <summary>所有无效输入都必须经公开恢复入口失败。</summary>
    /// <param name="xml">无效输入，不能作为模板重新准备。</param><returns>拒绝断言任务。</returns>
    private static async Task Reject(XDocument xml) { using MemoryStream stream=new(Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting))); await Assert.ThrowsAsync<InvalidDataException>(()=>new FpxPreparedLayoutReader().ReadAsync(stream)); }
}
