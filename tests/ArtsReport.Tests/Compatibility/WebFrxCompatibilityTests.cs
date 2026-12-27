using System.Buffers.Binary;
using System.Data;
using System.Xml.Linq;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility;

/// <summary>Web 二次封装使用同名列、独立表、无源尾带和连续纸时的真实模板回归。</summary>
public sealed class WebFrxCompatibilityTests
{
    /// <summary>跨表名称不得折叠为所在带同名字段。另存和重开后仍应保持表头归属及当前行。</summary>
    [Fact]
    public async Task QualifiedFieldsAndHeadersSurviveRoundTrip()
    {
        using var data = CreateTables();
        using var report = new Report();
        await report.LoadAsync(Template, new ReportLoadOptions { RejectUnsupportedContent = true, RestoreNativeWebDefaults = true }, default);
        report.RegisterData(data, "ds");
        CheckLayout(await report.PrepareAsync());
        string content = await report.SaveToStringAsync("test.frx");
        var xml = XDocument.Parse(content);
        Assert.Equal("[门店.名称]", (string?)xml.Descendants("TextObject").Single(x => (string?)x.Attribute("Name") == "Store").Attribute("Text"));
        Assert.Equal("Tail", (string?)xml.Descendants("DataHeaderBand").Single().Parent!.Attribute("Name"));
        Assert.DoesNotContain("北区", content);
        using var restored = new Report();
        await restored.LoadContentAsync(content, "test.frx");
        restored.RegisterData(data, "ds");
        CheckLayout(await restored.PrepareAsync());
    }

    /// <summary>物理打印没有预览灰条，预览输出继续遵守旧有几何。</summary>
    [Fact]
    public async Task PrintGeometryIsOptIn()
    {
        var layout = new ReportLayoutDocument { Pages = [new() { Width = 110, Height = 190 }, new() { Width = 110, Height = 190 }] };
        var context = new RenderContext { LayoutDocument = layout, Format = RenderFormat.Png };
        var exporter = new PngReportExporter();
        var preview = await exporter.RenderAsync(context);
        Assert.Equal(1462, BinaryPrimitives.ReadInt32BigEndian(preview.Content.AsSpan(20)));
        context.FormatOptions = new PngPrintOptions { TruncatePaperPixels = true };
        var print = await exporter.RenderAsync(context);
        Assert.Equal(415, BinaryPrimitives.ReadInt32BigEndian(print.Content.AsSpan(16)));
        Assert.Equal(1436, BinaryPrimitives.ReadInt32BigEndian(print.Content.AsSpan(20)));
    }

    /// <summary>空表不得借用主带的同名列或输出字段表达式原文。</summary>
    [Fact]
    public async Task EmptyTableDoesNotLeakCurrentRow()
    {
        using var data = CreateTables();
        data.Tables[1].Rows.Clear();
        using var report = new Report();
        await report.LoadAsync(Template);
        report.RegisterData(data, "ds");
        var page = Assert.Single((await report.PrepareAsync()).Pages);
        Assert.All(page.Bands.Where(b => b.SourceName == "Rows"), band =>
            Assert.Empty(Assert.IsType<TextLayoutContent>(band.Components[1].Content).Text));
    }

    /// <summary>测试程序集携带的独立 FRX 样本。</summary>
    private static string Template => Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "web-multiple-tables.frx");

    /// <summary>两个表都含名称列，主表有两行以验证游标。</summary>
    private static DataSet CreateTables()
    {
        var data = new DataSet();
        var orders = data.Tables.Add("订单");
        orders.Columns.Add("编号");
        orders.Columns.Add("名称");
        orders.Rows.Add("A001", "桌子");
        orders.Rows.Add("B002", "椅子");
        var shops = data.Tables.Add("门店");
        shops.Columns.Add("名称");
        shops.Rows.Add("北区");
        return data;
    }

    /// <summary>按实际准备对象核对记录顺序、跨表字段、静态二维码和嵌套表头。</summary>
    private static void CheckLayout(ReportLayoutDocument layout)
    {
        var page = Assert.Single(layout.Pages);
        Assert.Equal(new[] { "Rows", "Rows", "Header", "Tail" }, page.Bands.Select(b => b.SourceName));
        Assert.Equal(new[] { "桌子", "北区", "门店为北区", "椅子", "北区", "门店为北区" },
            page.Bands.SelectMany(b => b.Components).Select(c => c.Content).OfType<TextLayoutContent>().Select(t => t.Text));
        Assert.Equal(new[] { "A001", "12345678" }, page.Bands.Last().Components.Select(c => Assert.IsType<BarcodeLayoutContent>(c.Content).Value));
    }
}
