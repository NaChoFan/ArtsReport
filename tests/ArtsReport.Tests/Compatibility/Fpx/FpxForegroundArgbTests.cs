using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>准备快照前景ARGB的真实XML/Gzip往返、格级继承及旧协议严格边界。</summary>
public sealed class FpxForegroundArgbTests
{
    /// <summary>六个已有角色、六档alpha、两种归档形式的有限输入集。</summary>
    /// <returns>角色、alpha字节和是否压缩。</returns>
    public static IEnumerable<object[]> Colors()
    {
        foreach (string kind in new[] { "text", "barcode", "shape", "line", "table", "cell" })
            foreach (int alpha in new[] { 0, 1, 127, 128, 254, 255 })
                foreach (bool compress in new[] { false, true }) yield return [kind, alpha, compress];
    }

    /// <summary>原生TextFill仅保留RGB，明确前景元数据选v5；恢复完整ARGB且保持源对象。</summary>
    /// <param name="kind">已有组件或格级前景角色。</param><param name="alpha">明确alpha字节。</param><param name="compress">是否使用Gzip。</param>
    [Theory][MemberData(nameof(Colors))]
    public async Task ExplicitForegroundRoundTripsThroughVersionFive(string kind, int alpha, bool compress)
    {
        string color = $"#{alpha:X2}112233"; LayoutComponent component = Component(kind, color);
        byte[] bytes = await Write(component, compress); XDocument xml = Xml(bytes, compress);
        XElement visual = Visual(xml, kind);
        Assert.Equal("5", xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);
        Assert.Equal("#112233", visual.Attribute("TextFill")?.Value);
        Assert.Equal(color, visual.Attribute("ArtsReport.Foreground")?.Value);
        LayoutComponent restored = await Read(bytes);
        Assert.Equal(color, Color(restored, kind)); Assert.Equal(color, Color(component, kind));
        Assert.Equal(component.Bounds, restored.Bounds);
        if (kind == "table") Assert.Null(((TableLayoutContent)restored.Content!).Rows[0].Cells[0].Foreground);
    }

    /// <summary>明确RGB和null保持旧版本2及可空意图，不新增前景元数据。</summary>
    /// <param name="color">旧颜色输入。</param><param name="compress">XML或Gzip。</param>
    [Theory][InlineData(null, false)][InlineData(null, true)][InlineData("#112233", false)][InlineData("#112233", true)]
    public async Task OldRgbAndNullRemainVersionTwo(string? color, bool compress)
    {
        LayoutComponent component = Component("text", color); byte[] bytes = await Write(component, compress);
        XDocument xml = Xml(bytes, compress);
        Assert.Equal("2", xml.Root!.Attribute("ArtsReport.SnapshotVersion")?.Value);
        Assert.Null(Visual(xml, "text").Attribute("ArtsReport.Foreground"));
        Assert.Equal(color, (await Read(bytes)).Foreground);
    }

    /// <summary>旧版或无版本即使夹带合法前景元数据也必须明确拒绝。</summary>
    /// <param name="version">被降级或省略的快照版本。</param>
    [Theory][InlineData(null)][InlineData("1")][InlineData("2")][InlineData("3")][InlineData("4")]
    public async Task ForegroundMetadataRequiresVersionFive(string? version)
    {
        XDocument xml = Xml(await Write(Component("text", "#112233")));
        xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion", version);
        Visual(xml, "text").SetAttributeValue("ArtsReport.Foreground", "#80112233"); await Reject(xml);
    }

    /// <summary>前景专用属性不猜测RGB、短色、表达式或非法十六进制。</summary>
    /// <param name="value">非法元数据。</param>
    [Theory][InlineData("")][InlineData("#112233")][InlineData("#8123")][InlineData("[Field]")][InlineData("#801122GG")]
    public async Task InvalidOwnedForegroundFails(string value)
    {
        XDocument xml = Xml(await Write(Component("text", "#112233")));
        xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion", "5");
        Visual(xml, "text").SetAttributeValue("ArtsReport.Foreground", value); await Reject(xml);
    }

    /// <summary>缺失、不一致或原生八位色不能被自有元数据掩盖，保留原生严格规则。</summary>
    /// <param name="kind">三种实际读取路径。</param><param name="projection">无效原生投影；null表示缺失。</param>
    [Theory][InlineData("text", null)][InlineData("text", "#778899")][InlineData("text", "#80112233")]
    [InlineData("barcode", null)][InlineData("barcode", "#778899")][InlineData("barcode", "#80112233")]
    [InlineData("cell", null)][InlineData("cell", "#778899")][InlineData("cell", "#80112233")]
    public async Task InvalidNativeProjectionFails(string kind, string? projection)
    {
        XDocument xml = Xml(await Write(Component(kind, "#112233")));
        xml.Root!.SetAttributeValue("ArtsReport.SnapshotVersion", "5"); XElement visual = Visual(xml, kind);
        visual.SetAttributeValue("ArtsReport.Foreground", "#80112233"); visual.SetAttributeValue("TextFill", projection); await Reject(xml);
    }

    /// <summary>前景、组件背景/边框和专用笔画/填色同时带alpha时独立恢复。</summary>
    [Fact]
    public async Task VersionFiveRetainsOlderColorRoles()
    {
        LayoutComponent component = Component("shape", "#00112233"); component.Background = "#80776655"; component.BorderColor = "#40AABBCC";
        var shape = (ShapeLayoutContent)component.Content!; shape.StrokeColor = "#20CCDDEE"; shape.FillColor = "#FE445566";
        LayoutComponent restored = await Read(await Write(component)); var restoredShape = (ShapeLayoutContent)restored.Content!;
        Assert.Equal(component.Foreground, restored.Foreground); Assert.Equal(component.Background, restored.Background); Assert.Equal(component.BorderColor, restored.BorderColor);
        Assert.Equal(shape.StrokeColor, restoredShape.StrokeColor); Assert.Equal(shape.FillColor, restoredShape.FillColor);
    }

    /// <summary>前景颜色非法导致写出失败时，公开写出器须保留调用方既有流内容。</summary>
    [Fact]
    public async Task InvalidForegroundWritePreservesCallerStream()
    {
        using MemoryStream stream = new(); stream.Write([1, 2, 3]); long position = stream.Position;
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(stream, Layout(Component("text", "#801122GG")), "前景颜色", CancellationToken.None));
        Assert.Equal(new byte[] { 1, 2, 3 }, stream.ToArray()); Assert.Equal(position, stream.Position);
    }

    /// <summary>构造已有类型的冻结布局，不借模板表达式或数据源产生颜色。</summary>
    /// <param name="kind">测试角色。</param><param name="color">目标前景。</param><returns>不共享可变内容的组件。</returns>
    private static LayoutComponent Component(string kind, string? color)
    {
        LayoutComponent component = new() { ComponentKind = nameof(TextObject), SourceName = "Alpha", Bounds = new(5, 6, 40, 20), Foreground = color, Content = new TextLayoutContent { Text = "ABC" } };
        if (kind == "barcode") { component.ComponentKind = nameof(BarcodeObject); component.Content = new BarcodeLayoutContent { Kind = BarcodeKind.Code39, Value = "A", Modules = [true, false, true], ShowText = false }; }
        if (kind == "shape") { component.ComponentKind = nameof(ShapeObject); component.Content = new ShapeLayoutContent { StrokeColor = "#112233", FillColor = "#445566", StrokeWidth = 2 }; }
        if (kind == "line") { component.ComponentKind = nameof(LineObject); component.Content = new LineLayoutContent { Color = "#112233", StrokeWidth = 2 }; }
        if (kind is "table" or "cell")
        {
            component.ComponentKind = nameof(TableObject); component.Foreground = kind == "cell" ? "#445566" : color;
            component.Content = new TableLayoutContent { PreserveColumnWidths = true, ColumnWidths = [40], Rows = [new() { Height = 20, Cells = [new() { Text = "ABC", ColumnSpan = 1, RowSpan = 1, Foreground = kind == "cell" ? color : null }] }] };
        }
        return component;
    }

    /// <summary>读取指定角色的颜色，与被测内部实现无关。</summary>
    /// <param name="component">源或恢复后的组件。</param><param name="kind">已知角色。</param><returns>可能为空的前景。</returns>
    private static string? Color(LayoutComponent component, string kind) => kind == "cell" ? ((TableLayoutContent)component.Content!).Rows[0].Cells[0].Foreground : component.Foreground;

    /// <summary>把单个合成组件放入具有明确边界的准备页。</summary>
    /// <param name="component">合成组件。</param><returns>不取数的准备文档。</returns>
    private static ReportLayoutDocument Layout(LayoutComponent component) => new() { Pages = [new() { Width = 180, Height = 160, Bands = [new() { Components = [component] }] }] };

    /// <summary>调用正式公开写出器，保留真实XML或Gzip字节。</summary>
    /// <param name="component">冻结组件。</param><param name="compress">归档形式。</param><returns>完整准备文件。</returns>
    private static async Task<byte[]> Write(LayoutComponent component, bool compress = false)
    { using MemoryStream stream = new(); await new FpxPreparedLayoutWriter().WriteAsync(stream, Layout(component), "前景颜色", new FpxWriteOptions { Compress = compress }, CancellationToken.None); return stream.ToArray(); }

    /// <summary>通过公开恢复器读取实际字节，不重新准备。</summary>
    /// <param name="bytes">准备文件。</param><returns>唯一组件。</returns>
    private static async Task<LayoutComponent> Read(byte[] bytes)
    { using MemoryStream stream = new(bytes); return (await new FpxPreparedLayoutReader().ReadAsync(stream)).Layout.Pages.Single().Bands.Single().Components.Single(); }

    /// <summary>独立解压并解析实际输出，避免只断言恢复后的同源模型。</summary>
    /// <param name="bytes">准备文件。</param><param name="compress">是否压缩。</param><returns>可检查的XML树。</returns>
    private static XDocument Xml(byte[] bytes, bool compress = false)
    { using MemoryStream stream = new(bytes); if (!compress) return XDocument.Load(stream); using GZipStream gzip = new(stream, CompressionMode.Decompress); return XDocument.Load(gzip); }

    /// <summary>选择唯一目标节点，格级测试不会误查其父表。</summary>
    /// <param name="xml">准备文件。</param><param name="kind">目标角色。</param><returns>原生视觉节点。</returns>
    private static XElement Visual(XDocument xml, string kind) => kind == "cell" ? xml.Descendants("TableCell").Single() : xml.Descendants().Single(e => e.Attribute("Name")?.Value == "Alpha");

    /// <summary>无效XML必须经公开严格入口失败。</summary>
    /// <param name="xml">不可信颜色输入。</param><returns>拒绝断言任务。</returns>
    private static async Task Reject(XDocument xml)
    { using MemoryStream stream = new(Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting))); await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(stream)); }
}
