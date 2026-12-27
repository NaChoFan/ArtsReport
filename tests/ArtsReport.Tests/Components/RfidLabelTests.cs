using System.Text;
using System.Text.Json;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Export.Common.Images;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Components;

/// <summary>RFID 模板、准备、预览和授权 ZPL 文件测试。所有操作只处理内存字节，不访问设备。</summary>
public sealed class RfidLabelTests
{
    private const string Epc = "00112233445566778899aabb";

    /// <summary>从发布样本读取真实 FRX，验证单页图文条码和两区编码共存。</summary>
    /// <returns>样本导入、准备及文件验证任务。</returns>
    [Fact]
    public async Task InventorySampleProducesOnePhysicalLabel()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "rfid-label.frx");
        using var input = File.OpenRead(path);
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var page = Assert.Single(layout.Pages);
        Assert.Equal(100, page.Width);
        Assert.Equal(65, page.Height);
        var objects = page.Bands.SelectMany(b => b.Components).Select(c => c.Content).ToArray();
        Assert.NotEmpty(Assert.Single(objects.OfType<BarcodeLayoutContent>()).Modules);
        Assert.Equal("30000000000000000000A101", Assert.Single(objects.OfType<RfidLayoutContent>()).EpcHex);
        Assert.DoesNotContain("^RF", await Zpl(layout, null));
        string output = await Zpl(layout, new() { EnableRfidEncoding = true });
        Assert.Contains("^RFW,H,2,12,E^FD30000000000000000000A101^FS", output);
        Assert.Contains("^RFW,H,0,4,3^FD41423031^FS", output);
    }

    /// <summary>与已有工具相同的拖放、复制和撤销流程保留独立的两区模板，不对硬件进行任何操作。</summary>
    /// <returns>设计器的撤销及重做任务。</returns>
    [Fact]
    public async Task DesignerCopiesIndependentBanksAndSupportsUndo()
    {
        var state = new ArtsReport.Designer.WebAssembly.State.DesignerState();
        state.BeginComponentToolDrag(ArtsReport.Designer.WebAssembly.State.DesignerToolKind.Rfid);
        state.DropPaletteItem(state.SelectedBand!, 20, 5);
        var first = Assert.IsType<RFIDLabel>(state.SelectedComponent);
        RfidBankEncoder.ValidateDefinition(first);
        first.UserBank.Data = "ABCD";
        state.CopySelection();
        state.PasteSelection();
        var copy = Assert.IsType<RFIDLabel>(state.SelectedComponent);
        Assert.NotSame(first.EpcBank, copy.EpcBank);
        Assert.NotSame(first.UserBank, copy.UserBank);
        Assert.Equal("ABCD", copy.UserBank.Data);
        copy.UserBank.Data = "1234";
        Assert.Equal("ABCD", first.UserBank.Data);
        await state.UndoAsync();
        Assert.Single(state.SelectedBand!.Components.OfType<RFIDLabel>());
        await state.RedoAsync();
        Assert.Equal(2, state.SelectedBand!.Components.OfType<RFIDLabel>().Count());
    }

    /// <summary>报表带和容器中的标签均可通过静态 XML、源生成 JSON 和 FRX 保留两区配置。</summary>
    /// <param name="name">要验证的模板格式。</param>
    /// <returns>完整保存和重开任务。</returns>
    [Theory]
    [InlineData("rfid.frx")]
    [InlineData("rfid.artsreport.xml")]
    [InlineData("rfid.artsreport.json")]
    public async Task TemplateRoundTripRetainsBothBanks(string name)
    {
        var service = new ReportTemplateService([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        RFIDLabel first = Label();
        RFIDLabel second = new()
        {
            Name = "Bound", UseAdjustForEPC = true, EpcBank = { DataColumn = "Items.Code" },
            UserBank = { Expression = "[Parameters.Lot]", Offset = 4, DataFormat = RfidBankFormat.Ascii },
        };
        var report = Document(first, new ContainerObject { Name = "Container", Components = [second] });
        using var file = new MemoryStream();
        await service.SaveAsync(file, name, report);
        file.Position = 0;
        var saved = await service.LoadAsync(file, name);
        var components = saved.Pages[0].Bands[0].Components;
        Assert.Equal(Epc, Assert.IsType<RFIDLabel>(components[0]).EpcBank.Data);
        var nested = Assert.IsType<RFIDLabel>(Assert.Single(Assert.IsType<ContainerObject>(components[1]).Components));
        Assert.Equal("Items.Code", nested.EpcBank.DataColumn);
        Assert.Equal(2, nested.EpcBank.Offset);
        Assert.True(nested.UseAdjustForEPC);
        Assert.Equal(4, nested.UserBank.Offset);
        Assert.Equal(RfidBankFormat.Ascii, nested.UserBank.DataFormat);
        Assert.Contains("Lot", nested.UserBank.Expression);
    }

    /// <summary>只有宿主明确授权的 ZPL 文件含 RFID 命令。可打印 ASCII 转为十六进制，原文不能提前结束标签。</summary>
    /// <returns>检查实际输出字节和 HTML 预览。</returns>
    [Fact]
    public async Task CommandsAreOptInAndPayloadCannotInjectZpl()
    {
        var label = Label();
        label.UserBank.Data = "^XZ~";
        label.UserBank.DataFormat = RfidBankFormat.Ascii;
        label.UserBank.Offset = 3;
        var layout = await new ReportLayoutEngine().LayoutAsync(Document(label), new());
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout, Purpose = RenderPurpose.Preview });
        string preview = Encoding.UTF8.GetString(html.Content);
        Assert.Contains("report-rfid", preview);
        Assert.Contains("EPC 96", preview);
        Assert.DoesNotContain(Epc, preview, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("^XZ", preview);
        Assert.DoesNotContain("^RF", await Zpl(layout, null));
        var json = JsonSerializer.Deserialize<ZplExportOptions>("""{"EnableRfidEncoding":true}""");
        Assert.DoesNotContain("^RF", await Zpl(layout, json));
        var enabled = new ZplExportOptions { EnableRfidEncoding = true };
        string output = await Zpl(layout, enabled);
        Assert.Contains("^RFW,H,2,12,E^FD00112233445566778899AABB^FS", output);
        Assert.Contains("^RFW,H,3,4,3^FD5E585A7E^FS", output);
        Assert.Equal(2, output.Split("^XZ").Length);
        Assert.DoesNotContain("~", output);
        Assert.DoesNotContain("^RF", await Zpl(layout, null));
        await Assert.ThrowsAsync<ReportRenderingException>(() => Zpl(layout, enabled, RenderPurpose.Preview));
    }

    /// <summary>每个物理页面使用当前行的独立求值快照，不沿用静态占位文字或其他行数据。</summary>
    /// <returns>双行数据生成两个独立标签的任务。</returns>
    [Fact]
    public async Task DataColumnAndExpressionAreFrozenPerPhysicalPage()
    {
        RFIDLabel label = new()
        {
            Name = "Row", UseAdjustForEPC = true,
            EpcBank = { DataColumn = "Items.Code", Data = "FFFF" },
            UserBank = { Expression = "lot", DataFormat = RfidBankFormat.Ascii },
        };
        var report = Document(label);
        var band = report.Pages[0].Bands[0];
        band.Kind = ReportBandKind.Data;
        band.DataSourceName = "Items";
        band.Height = 25;
        var options = new ReportLayoutOptions { EvaluateExpression = (expression, context) => expression == "lot" ? context.GetCurrentFieldValue("Lot") : null };
        options.ExecutionContext.SetTable(new ReportDataTable("Items",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Code"] = "0012", ["Lot"] = "A1" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Code"] = new byte[] { 0xAA, 0xBB }, ["Lot"] = "B2" }),
        ]));
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(2, layout.Pages.Count);
        label.EpcBank.DataColumn = "Missing";
        string[] pages = (await Zpl(layout, new() { EnableRfidEncoding = true })).Split("^XZ");
        Assert.Contains("^RFW,H,2,2,A^FD0012^FS", pages[0]);
        Assert.Contains("^RFW,H,0,2,3^FD4131^FS", pages[0]);
        Assert.Contains("^RFW,H,2,2,A^FDAABB^FS", pages[1]);
        Assert.Contains("^RFW,H,0,2,3^FD4232^FS", pages[1]);
        await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, options));
    }

    /// <summary>按输出用途过滤父容器，单页不得向同一标签写入两套配置。</summary>
    /// <returns>经过实际布局和导出的过滤验证任务。</returns>
    [Fact]
    public async Task HiddenSubtreesAreFilteredBeforeCheckingForDuplicates()
    {
        var nested = new ContainerObject { Name = "Group", Exportable = false, Components = [Label()] };
        var report = Document(nested);
        var engine = new ReportLayoutEngine();
        var enabled = new ZplExportOptions { EnableRfidEncoding = true };
        var layout = await engine.LayoutAsync(report, new());
        Assert.DoesNotContain("^RF", await Zpl(layout, enabled));
        Assert.Contains("^RFW", await Zpl(layout, enabled, RenderPurpose.Print));
        nested.Exportable = true;
        nested.Components.Add(new RFIDLabel { Name = "Extra", UserBank = { Data = "0001" } });
        layout = await engine.LayoutAsync(report, new());
        await Assert.ThrowsAsync<ReportRenderingException>(() => Zpl(layout, enabled));
    }

    /// <summary>校验 EPC 容量、完整字、字符集、地址和绑定互斥，拒绝未配置标签。</summary>
    [Fact]
    public void InvalidBankDefinitionsFailWithoutPaddingOrTruncation()
    {
        foreach (var label in new RFIDLabel[]
        {
            new(), new() { EpcBank = { Data = "0011" } }, new() { EpcBank = { Data = Epc, Offset = 1 } },
            new() { EpcBank = { Data = new string('0', 128) }, UseAdjustForEPC = true },
            new() { UserBank = { Data = "123" } }, new() { UserBank = { Data = "^XZ~" } },
            new() { UserBank = { Data = "汉字", DataFormat = RfidBankFormat.Ascii } },
            new() { UserBank = { Data = "AA\nB", DataFormat = RfidBankFormat.Ascii } },
            new() { UserBank = { Data = "00112233", Offset = 65535 } },
            new() { UserBank = { Data = new string('1', 516) } },
            new() { UserBank = { DataColumn = "Value", Expression = "other" } },
        })
            Assert.Throws<InvalidDataException>(() => RfidBankEncoder.ValidateDefinition(label));
    }

    /// <summary>在模板导入边界拒绝受限操作、无效格式及错误偏移，不记录模板中的敏感属性值。</summary>
    /// <param name="attribute">模拟不受支持的模板属性。</param>
    /// <returns>拒绝无效 FRX 的验证任务。</returns>
    [Theory]
    [InlineData("AccessPassword='secret-marker'")]
    [InlineData("LockEPCBank='secret-marker'")]
    [InlineData("TIDBank.Data='secret-marker'")]
    [InlineData("EpcBank.Offset='0'")]
    [InlineData("EpcBank.DataFormat='unknown'")]
    [InlineData("UseAdjustForEPC='sometimes'")]
    public async Task RestrictedFrxFieldsAreExplicitlyRejected(string attribute)
    {
        string xml = $"<Report><ReportPage Name='Page1'><ReportTitleBand Name='Title' Height='50'><RFIDLabel Name='Tag' EpcBank.Data='{Epc}' {attribute}/></ReportTitleBand></ReportPage></Report>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(stream, new()));
        Assert.DoesNotContain("secret-marker", error.Message);
    }

    /// <summary>创建固定长度的测试 EPC。</summary>
    /// <returns>不访问硬件的标签定义。</returns>
    private static RFIDLabel Label() => new() { Name = "Tag", EpcBank = { Data = Epc } };

    /// <summary>创建一张较小的物理标签纸，提高栅格回归效率。</summary>
    /// <param name="components">要排版的组件。</param>
    /// <returns>可直接交给引擎的报表。</returns>
    private static ReportDocument Document(params ReportComponent[] components) => new()
    {
        Pages = [new ReportPage
        {
            Settings = new() { Width = 60, Height = 35, LeftMargin = 2, RightMargin = 2, TopMargin = 2, BottomMargin = 2 },
            Bands = [new() { Name = "Label", Kind = ReportBandKind.ReportTitle, Height = 12, Components = [.. components] }],
        }],
    };

    /// <summary>生成内存中的 ASCII 文件，不调用驱动或打印机。</summary>
    /// <param name="layout">物理页。</param>
    /// <param name="options">可选的进程内授权。</param>
    /// <param name="purpose">当前输出用途。</param>
    /// <returns>可做字节级断言的 ZPL 内容。</returns>
    private static async Task<string> Zpl(ReportLayoutDocument layout, ZplExportOptions? options, RenderPurpose purpose = RenderPurpose.Export)
    {
        var output = await new RasterReportExporter(RenderFormat.Zpl).RenderAsync(new()
        {
            Format = RenderFormat.Zpl, LayoutDocument = layout, FormatOptions = options, Purpose = purpose,
        });
        return Encoding.ASCII.GetString(output.Content);
    }
}
