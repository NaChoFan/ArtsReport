using System.Text;
using System.Xml.Linq;
using System.Xml.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Tables;

/// <summary>原生RepeatRowHeaders横向重复固定列、RepeatColumnHeaders纵向重复固定行，两轴不能串用。</summary>
public sealed class TableAxisRepeatTests
{
    /// <summary>关闭总开关后，两种页序中独立轴重复仍按各自开关执行。</summary>
    [Theory]
    [InlineData(false, false, "AcrossThenDown")]
    [InlineData(true, false, "AcrossThenDown")]
    [InlineData(false, true, "AcrossThenDown")]
    [InlineData(true, true, "AcrossThenDown")]
    [InlineData(false, false, "DownThenAcross")]
    [InlineData(true, false, "DownThenAcross")]
    [InlineData(false, true, "DownThenAcross")]
    [InlineData(true, true, "DownThenAcross")]
    public async Task AxisFlagsAreIndependent(bool rowHeaders, bool columnHeaders, string order)
    {
        ReportDocument report = await ReadAsync(rowHeaders, columnHeaders, order);
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (expression, _) => expression.Trim('[', ']'),
        });
        Assert.Equal(4, layout.Pages.Count);
        TableLayoutContent[] tables = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => Assert.IsType<TableLayoutContent>(component.Content)).ToArray();
        string[] cells = tables.SelectMany(table => table.Rows).SelectMany(row => row.Cells).Select(cell => cell.Text).ToArray();
        Assert.Equal(rowHeaders ? 2 : 1, cells.Count(text => text == "R1C1"));
        Assert.Equal(columnHeaders ? 2 : 1, cells.Count(text => text == "H5"));
        Assert.Equal((rowHeaders ? 2 : 1) * (columnHeaders ? 2 : 1), cells.Count(text => text == "H1"));
        Assert.Equal(1, cells.Count(text => text == "R4C5"));
        Assert.All(tables, table => Assert.Equal(rowHeaders ? 1 : 0, table.HeaderColumnCount));
    }

    /// <summary>总开关为真时覆盖两个false轴开关，不能把轴开关误作否决。</summary>
    [Theory]
    [InlineData("AcrossThenDown")]
    [InlineData("DownThenAcross")]
    public async Task MasterFlagEnablesBothAxes(string order)
    {
        ReportDocument report = await ReadAsync(false, false, order);
        Table(report).RepeatHeader = true;
        ReportLayoutDocument layout = await LayoutAsync(report);
        string[] cells = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .SelectMany(component => ((TableLayoutContent)component.Content!).Rows).SelectMany(row => row.Cells).Select(cell => cell.Text).ToArray();
        Assert.Equal(4, cells.Count(text => text == "H1"));
        Assert.False(Table(report).RepeatRowHeaders); Assert.False(Table(report).RepeatColumnHeaders);
    }

    /// <summary>JSON/XML/FRX分别保存两个独立声明，不把有效或结果写回原始开关。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ThreeFormatsRetainIndependentDeclarations(int format)
    {
        ReportDocument report = await ReadAsync(true, false, "AcrossThenDown");
        IReportTemplateSerializer serializer = format switch
        {
            0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer(),
        };
        using MemoryStream stream = new();
        await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        TableObject table = Table(await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true }));
        Assert.False(table.RepeatHeader); Assert.True(table.RepeatRowHeaders); Assert.False(table.RepeatColumnHeaders);
        Assert.Equal(1, table.HeaderRowCount); Assert.Equal(1, table.HeaderColumnCount);
    }

    /// <summary>以旧XmlSerializer为独立对照确认新字段不是静态XML自读自写的假阳性。</summary>
    [Fact]
    public async Task StaticXmlMatchesLegacyForBothFlags()
    {
        ReportDocument report = await ReadAsync(true, true, "AcrossThenDown");
        XmlSerializer legacy = new(typeof(ReportDocument));
        using MemoryStream stream = new(); legacy.Serialize(stream, report); stream.Position = 0;
        ReportDocument reopened = await new XmlReportTemplateSerializer().ReadAsync(stream, new());
        Assert.True(Table(reopened).RepeatRowHeaders); Assert.True(Table(reopened).RepeatColumnHeaders);
        stream.SetLength(0);
        await new XmlReportTemplateSerializer().WriteAsync(report, stream, new()); stream.Position = 0;
        TableObject oldReader = Table((ReportDocument)legacy.Deserialize(stream)!);
        Assert.True(oldReader.RepeatRowHeaders); Assert.True(oldReader.RepeatColumnHeaders);
    }

    /// <summary>设计器改轴不改总开关和固定计数，空操作不新增撤销事务。</summary>
    [Fact]
    public async Task DesignerAxisEditIsSingleUndo()
    {
        DesignerState state = new();
        ReportDocument report = await ReadAsync(false, false, "AcrossThenDown");
        using MemoryStream stream = new(); await new JsonReportTemplateSerializer().WriteAsync(report, stream, new());
        await state.OpenTemplateAsync(Encoding.UTF8.GetString(stream.ToArray()), "axis.json");
        state.UpdateTableAxisRepeat(Table(state.Report), true, false);
        state.UpdateTableAxisRepeat(Table(state.Report), true, false);
        await state.UndoAsync();
        Assert.False(Table(state.Report).RepeatRowHeaders); Assert.False(Table(state.Report).RepeatColumnHeaders);
        Assert.False(Table(state.Report).RepeatHeader); Assert.Equal(1, Table(state.Report).HeaderColumnCount);
        await state.RedoAsync(); Assert.True(Table(state.Report).RepeatRowHeaders);
    }

    /// <summary>单轴重复布局进入六个真实导出器后仍保留完整四页结构。</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task IndependentAxesExportSixFormats(bool rows, bool columns)
    {
        ReportLayoutDocument layout = await LayoutAsync(await ReadAsync(rows, columns, "AcrossThenDown"));
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout, "R4C5");
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];

    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report) => new ReportLayoutEngine().LayoutAsync(report,
        new() { EvaluateExpression = (expression, _) => expression.Trim('[', ']') });

    private static async Task<ReportDocument> ReadAsync(bool rows, bool columns, string order)
    {
        string fixture = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-axis-repeat.frx");
        XDocument xml = XDocument.Load(fixture);
        XElement table = xml.Descendants("TableObject").Single();
        table.SetAttributeValue("RepeatHeaders", false);
        table.SetAttributeValue("RepeatRowHeaders", rows);
        table.SetAttributeValue("RepeatColumnHeaders", columns);
        table.SetAttributeValue("Layout", order);
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(xml.ToString()));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}
