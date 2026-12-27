using System.Text;
using System.Xml.Linq;
using System.Xml.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Tables;

/// <summary>原生CanBreak控制按高度自动分页，显式行PageBreak仍生效，不等同于RowSpan原子开关。</summary>
public sealed class TableVerticalPaginationTests
{
    /// <summary>关闭自动纵向分页时允许整段超出页高，但不关闭横向切列或显式行换页。</summary>
    [Theory]
    [InlineData("AcrossThenDown", false, 2)]
    [InlineData("DownThenAcross", false, 2)]
    [InlineData("AcrossThenDown", true, 4)]
    [InlineData("DownThenAcross", true, 4)]
    public async Task NativeFalseSkipsOnlyHeightDrivenCuts(string order, bool forceBreak, int expectedPages)
    {
        ReportDocument report = await ReadAsync(order, forceBreak);
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(expectedPages, layout.Pages.Count);
        TableLayoutContent[] tables = Tables(layout);
        Assert.Equal(expectedPages, tables.Length);
        Assert.Equal(1, tables.SelectMany(table => table.Rows).SelectMany(row => row.Cells).Count(cell => cell.Text == "R4C5"));
        if (!forceBreak) Assert.All(tables, table => Assert.Equal(5, table.Rows.Count));
    }

    /// <summary>三格式分别保存自动分页与合并格开关，旧Core默认行为不依赖原生CanBreak借位。</summary>
    [Theory]
    [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, false)]
    [InlineData(0, true)] [InlineData(1, true)] [InlineData(2, true)]
    public async Task IndependentIntentRoundTrips(int format, bool legacyCore)
    {
        ReportDocument report = await ReadAsync("AcrossThenDown", false);
        TableObject table = Table(report);
        Assert.False(table.VerticalPagination); Assert.True(table.CanBreak);
        if (legacyCore) { table.VerticalPagination = true; table.CanBreak = false; }
        IReportTemplateSerializer serializer = format switch
        {
            0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer(),
        };
        using MemoryStream stream = new(); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        if (format == 2)
        {
            XDocument xml = XDocument.Load(stream);
            XElement element = xml.Descendants("TableObject").Single();
            Assert.Equal(legacyCore, bool.Parse(element.Attribute("CanBreak")!.Value));
            Assert.Equal(!legacyCore, bool.Parse(element.Attribute("ArtsReport.SplitRowSpans")!.Value));
            stream.Position = 0;
        }
        ReportDocument reopened = await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true });
        Assert.Equal(legacyCore, Table(reopened).VerticalPagination);
        Assert.Equal(!legacyCore, Table(reopened).CanBreak);
        Assert.Equal(legacyCore ? 4 : 2, (await new ReportLayoutEngine().LayoutAsync(reopened, new())).Pages.Count);
    }

    /// <summary>旧产品FRX标记自动迁移，无标记历史文件可显式迁移，新标记不被旧模式覆盖。</summary>
    [Theory]
    [InlineData(true, false, false, true, false)]
    [InlineData(false, true, false, true, false)]
    [InlineData(false, false, false, false, true)]
    [InlineData(true, true, true, false, true)]
    public async Task FrxMigrationHasExplicitPriority(bool oldMarker, bool legacyOption, bool newMarker, bool vertical, bool split)
    {
        XDocument xml = SourceXml("AcrossThenDown", false);
        XElement element = xml.Descendants("TableObject").Single();
        if (oldMarker) element.SetAttributeValue("ArtsReport.HorizontalPagination", true);
        if (newMarker) element.SetAttributeValue("ArtsReport.SplitRowSpans", true);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(xml.ToString()));
        ReportDocument report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { UseLegacyTableCanBreak = legacyOption });
        Assert.Equal(vertical, Table(report).VerticalPagination); Assert.Equal(split, Table(report).CanBreak);
    }

    /// <summary>旧JSON/XML没有新字段时默认继续自动分页，不能把缺省bool误当false。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OldProductTemplatesDefaultToAutomaticPagination(bool xmlFormat)
    {
        ReportDocument report = await ReadAsync("AcrossThenDown", false);
        Table(report).CanBreak = false;
        IReportTemplateSerializer serializer = xmlFormat ? new XmlReportTemplateSerializer() : new JsonReportTemplateSerializer();
        using MemoryStream stream = new(); await serializer.WriteAsync(report, stream, new());
        string content = Encoding.UTF8.GetString(stream.ToArray());
        if (xmlFormat)
        {
            stream.Position = 0;
            XDocument xml = XDocument.Load(stream); xml.Descendants("VerticalPagination").Remove(); content = xml.ToString();
        }
        else
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(content)!;
            json["pages"]![0]!["bands"]![0]!["components"]![0]!.AsObject().Remove("verticalPagination");
            content = json.ToJsonString();
        }
        using MemoryStream old = new(Encoding.UTF8.GetBytes(content));
        TableObject reopened = Table(await serializer.ReadAsync(old, new()));
        Assert.True(reopened.VerticalPagination); Assert.False(reopened.CanBreak);
        Assert.True(new TableObject().VerticalPagination); Assert.False(new TableObject().CanBreak);
    }

    /// <summary>设计器事务只改变自动分页，不联动合并格开关，无操作不新增撤销项。</summary>
    [Fact]
    public async Task DesignerVerticalFlagIsIndependentUndo()
    {
        DesignerState state = new();
        TableObject table = new() { Name = "T", CanBreak = true };
        state.Report.Pages[0].Bands[0].Components.Add(table);
        state.UpdateTableVerticalPagination(table, false); state.UpdateTableVerticalPagination(table, false);
        Assert.False(table.VerticalPagination); Assert.True(table.CanBreak);
        await state.UndoAsync();
        TableObject restored = state.Report.Pages[0].Bands[0].Components.OfType<TableObject>().Single();
        Assert.True(restored.VerticalPagination); Assert.True(restored.CanBreak);
    }

    /// <summary>单列未启用横向分页时遵守相同纵向语义，显式换页不依赖宽表入口。</summary>
    [Theory]
    [InlineData(false, 1)] [InlineData(true, 2)]
    public async Task VerticalOnlyPipelineHonorsNativeFalse(bool forceBreak, int pages)
    {
        ReportDocument report = await ReadAsync("AcrossThenDown", forceBreak);
        Table(report).HorizontalPagination = false;
        Assert.Equal(pages, (await new ReportLayoutEngine().LayoutAsync(report, new())).Pages.Count);
    }

    /// <summary>关闭自动纵向分页不会拒绝超高单行；整段几何保留而不是伪造多页。</summary>
    [Theory]
    [InlineData("AcrossThenDown")]
    [InlineData("DownThenAcross")]
    public async Task OversizedRowIsPreservedWithoutAutomaticCuts(string order)
    {
        ReportDocument report = await ReadAsync(order, false);
        Table(report).Rows[1].Height = 80;
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(2, layout.Pages.Count);
        Assert.All(Tables(layout), table => Assert.Equal(80, table.Rows[1].Height));
    }

    /// <summary>显式行换页跨合并格时原生false仍允许切片，不能重新当成合并格原子限制。</summary>
    [Theory]
    [InlineData("AcrossThenDown")]
    [InlineData("DownThenAcross")]
    public async Task ExplicitBreakCanSplitNativeMergedCell(string order)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-rowspan-pages.frx");
        XDocument xml = XDocument.Load(path);
        XElement element = xml.Descendants("TableObject").Single();
        element.SetAttributeValue("CanBreak", false); element.SetAttributeValue("Layout", order);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(xml.ToString()));
        ReportDocument report = await new FrxReportTemplateSerializer().ReadAsync(stream, new());
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        Assert.Equal(4, layout.Pages.Count);
        string text = string.Join("\n", Tables(layout).SelectMany(table => table.Rows).SelectMany(row => row.Cells).Select(cell => cell.Text));
        foreach (char letter in "ABCDEFGHIJ") Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, $"Span-{letter}"));
    }

    /// <summary>旧XmlSerializer独立读写对照覆盖新字段false，防止静态编解码错用true初值。</summary>
    [Fact]
    public async Task LegacyXmlSerializerAgreesOnDisabledVerticalPagination()
    {
        ReportDocument report = await ReadAsync("AcrossThenDown", false);
        XmlSerializer legacy = new(typeof(ReportDocument));
        using MemoryStream stream = new(); legacy.Serialize(stream, report); stream.Position = 0;
        Assert.False(Table(await new XmlReportTemplateSerializer().ReadAsync(stream, new())).VerticalPagination);
        stream.SetLength(0);
        await new XmlReportTemplateSerializer().WriteAsync(report, stream, new()); stream.Position = 0;
        Assert.False(Table((ReportDocument)legacy.Deserialize(stream)!).VerticalPagination);
    }

    /// <summary>有强制换页的两纵段两横页在六格式中保留完整四页结构。</summary>
    [Fact]
    public async Task ForcedBreakExportsSixFormats()
    {
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(await ReadAsync("AcrossThenDown", true), new());
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout, "R4C5");
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];

    private static TableLayoutContent[] Tables(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(component => Assert.IsType<TableLayoutContent>(component.Content)).ToArray();

    private static async Task<ReportDocument> ReadAsync(string order, bool forceBreak)
    {
        XDocument xml = SourceXml(order, forceBreak);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(xml.ToString()));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }

    private static XDocument SourceXml(string order, bool forceBreak)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-no-auto-pages.frx");
        XDocument xml = XDocument.Load(path);
        XElement table = xml.Descendants("TableObject").Single();
        table.SetAttributeValue("CanBreak", false); table.SetAttributeValue("Layout", order);
        if (forceBreak) table.Elements("TableRow").ElementAt(2).SetAttributeValue("PageBreak", true);
        return xml;
    }
}
