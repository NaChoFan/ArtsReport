using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;
using ArtsReport.Layout;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using System.Security.Cryptography;
using System.Text;

namespace ArtsReport.Tests.Compatibility;

/// <summary>完整官方Table.frx快照的已支持网格及未支持动态/嵌入内容，不能删减原样本规避诊断。</summary>
public sealed class OfficialTableCompatibilityTests
{
    /// <summary>ManualBuild未实现时必须报告而且保留事件绑定，不能把动态表悄悄当静态模板导入。</summary>
    [Fact]
    public async Task ManualBuildEventsArePreservedAndDiagnosed()
    {
        ReportLoadOptions options = new() { AllowScripts = true };
        await using FileStream input = File.OpenRead(Sample()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        var tables = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>().ToArray();
        Assert.Equal(3, tables.Length);
        Assert.Contains(options.Diagnostics, item => item.Code == "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED" && item.Path.Contains("Table2", StringComparison.Ordinal));
        Assert.Contains(tables.Single(table => table.Name == "Table2").ScriptEvents, item => item.EventName == "ManualBuild" && item.Code == "Table2_ManualBuild");
        var original = XDocument.Load(Sample()); Assert.Equal(original.Root!.Element("ScriptText")!.Value, report.ScriptCode);
    }

    /// <summary>静态表可见格位置和覆盖数据完整，自动行列策略不能因官方样本而丢失。</summary>
    [Fact]
    public async Task StaticGridRetainsNativeSpansAndSizing()
    {
        await using FileStream input = File.OpenRead(Sample()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        var table = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>().Single(table => table.Name == "Table1");
        Assert.Equal(new[] { 2, 3, 3 }, table.Rows.Select(row => row.Cells.Count));
        Assert.Equal(3, table.Rows[0].Cells[0].ColumnSpan); Assert.Equal(3, table.Rows[0].Cells[1].RowSpan);
        Assert.Equal(new[] { 2, 1, 1 }, table.Rows.Select(row => row.CoveredCells.Count));
        Assert.True(table.Columns[1].AutoSize); Assert.True(table.Rows[1].AutoSize);
    }

    /// <summary>固定完整快照及嵌入/脚本节点数量，禁止通过删改源模板来让门禁变绿。</summary>
    [Fact]
    public void FullOfficialSnapshotRemainsUnmodified()
    {
        Assert.Equal("29B0B1E502C5969004FBB20E76520060F39BB6503CB87F23004EB41F19E91FD0", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Sample()))));
        var xml = XDocument.Load(Sample()); Assert.Equal(3, xml.Descendants("TableObject").Count());
        Assert.Single(xml.Descendants("CheckBoxObject")); Assert.Equal(2, xml.Descendants("PictureObject").Count());
        Assert.Contains("Table2.PrintRow(1)", xml.Root!.Element("ScriptText")!.Value);
        Assert.Contains("Table3.PrintColumn(2)", xml.Root.Element("ScriptText")!.Value);
    }

    /// <summary>静态表复选框可还原，两张嵌图与两个动态构建事件仍逐项定位。</summary>
    [Fact]
    public async Task OfficialDiagnosticsCoverEmbeddedDynamicAndBorderSemantics()
    {
        ReportLoadOptions options = new(); await using FileStream input = File.OpenRead(Sample());
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        var child = Assert.Single(Tables(report)[0].Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Components));
        Assert.Equal("CheckBox1", Assert.IsType<CheckBoxObject>(child).Name);
        Assert.Equal(4, options.Diagnostics.Count);
        Assert.Equal(2, options.Diagnostics.Count(item => item.Code == "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED"));
        var pictures = options.Diagnostics.Where(item => item.Code == "FRX_TABLE_CELL_CONTENT_UNSUPPORTED").ToArray();
        Assert.Equal(2, pictures.Length);
        Assert.Contains("Picture1", pictures[0].Path);
        Assert.Contains("Picture2", pictures[1].Path);
        Assert.DoesNotContain(options.Diagnostics, item => item.Code == "FRX_TABLE_CELL_BORDER_UNSUPPORTED");
        Assert.DoesNotContain(options.Diagnostics, item => item.Code == "FRX_TABLE_FIXED_COLUMNS_UNSUPPORTED");
        Assert.All(options.Diagnostics, item => { Assert.True(item.Line > 0); Assert.True(item.Column > 0); Assert.Contains("Table", item.Path); });
    }

    /// <summary>严格模式通过首张静态表后，仍须拒绝第二张表的动态构建事件。</summary>
    [Fact]
    public async Task StrictOfficialLoadRejectsUnmodeledDynamicTable()
    {
        await using FileStream input = File.OpenRead(Sample());
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
        Assert.Contains("FRX_TABLE_MANUAL_BUILD_UNSUPPORTED", error.Message); Assert.Contains("Table2", error.Message);
    }

    /// <summary>各类未实现表格行为在没有别的故障时也能独立触发严格诊断。</summary>
    [Theory]
    [InlineData("ManualBuildEvent='Build'", "", "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED")]
    [InlineData("Layout='Wrapped'", "", "FRX_TABLE_WRAPPED_UNSUPPORTED")]
    [InlineData("", "Border.LeftLine.Style='Dash'", "FRX_TABLE_CELL_BORDER_UNSUPPORTED")]
    public async Task StrictCapabilityBoundariesAreIndependent(string tableAttributes, string cellAttributes, string code)
    {
        string source = $"<Report><ReportPage><ReportTitleBand><TableObject {tableAttributes}><TableRow><TableCell {cellAttributes}/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
        Assert.Contains(code, error.Message);
    }

    /// <summary>完整导入模型的三格式往返保留全部已建模行/格名称、原脚本及两条构建事件；不是未支持内容的无损承诺。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ModeledIdentitiesAndManualBindingsRoundTrip(int format)
    {
        await using FileStream input = File.OpenRead(Sample()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new()); var tables = Tables(report);
        var original = XDocument.Load(Sample());
        Assert.Equal(original.Descendants("TableRow").Select(row => (string?)row.Attribute("Name")), tables.SelectMany(table => table.Rows).Select(row => row.Name));
        var names = tables.SelectMany(table => table.Rows).SelectMany(row => row.Cells.Concat(row.CoveredCells.Select(item => item.Cell))).Select(cell => cell.Name).OrderBy(name => name, StringComparer.Ordinal);
        Assert.Equal(original.Descendants("TableCell").Select(cell => (string?)cell.Attribute("Name")).OrderBy(name => name, StringComparer.Ordinal), names);
        Assert.Equal(2, tables.Sum(table => table.ScriptEvents.Count(item => item.EventName == "ManualBuild")));
        Assert.Equal(original.Root!.Element("ScriptText")!.Value, report.ScriptCode);
        using MemoryStream frx = new(); await new FrxReportTemplateSerializer().WriteAsync(report, frx, new()); frx.Position = 0;
        var physical = XDocument.Load(frx).Descendants("TableObject").First(table => (string?)table.Attribute("Name") == "Table1").Elements("TableRow").First();
        Assert.Equal(new[] { "Cell1", "Cell2", "Cell3", "Cell4" }, physical.Elements("TableCell").Select(cell => (string?)cell.Attribute("Name")));
    }

    /// <summary>保存再重开后仍不能静默输出未执行ManualBuild的设计表格。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task DynamicTableCannotSilentlyRenderAsStaticAfterRoundTrip(int format)
    {
        await using FileStream input = File.OpenRead(Sample()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new());
        IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0; report = await serializer.ReadAsync(saved, new());
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, new()));
        Assert.Contains("ManualBuild", error.Message); Assert.Contains("Table2", error.Message);
    }

    /// <summary>验证原始静态表的字体测量与复选框位置，不执行其他表的动态脚本。</summary>
    [Fact]
    public async Task StaticModeledGridUsesRealFontSizingWithoutMutatingSnapshot()
    {
        await using FileStream input = File.OpenRead(Sample()); var imported = await new FrxReportTemplateSerializer().ReadAsync(input, new()); var source = Tables(imported)[0];
        double originalWidth = source.Width, originalHeight = source.Rows[1].Height;
        ReportDocument projection = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.ReportTitle, Height = 60, Components = [source] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(projection, new() { TextMeasurer = new SkiaReportTextMeasurer() });
        var components = layout.Pages[0].Bands[0].Components;
        Assert.Equal(2, components.Count);
        var component = components[0]; var content = Assert.IsType<TableLayoutContent>(component.Content);
        Assert.Equal("CheckBox1", components[1].SourceName);
        Assert.IsType<CheckBoxLayoutContent>(components[1].Content);
        Assert.Equal(component.Bounds.Left + content.ResolveColumnWidths(component.Bounds.Width).Take(2).Sum() + 12.5, components[1].Bounds.Left, 2);
        Assert.Equal(component.Bounds.Top + content.Rows.Take(2).Sum(row => row.Height) + 10, components[1].Bounds.Top, 2);
        Assert.Equal(new[] { 2, 3, 3 }, content.Rows.Select(row => row.Cells.Count)); Assert.Equal(4, content.ResolveColumnWidths(component.Bounds.Width).Count);
        Assert.True(content.ColumnWidths[1] > 20); Assert.Equal(originalWidth, source.Width); Assert.Equal(originalHeight, source.Rows[1].Height);
    }

    /// <summary>显式移除未实现事件后可以重试预览；失败期间不丢模板和事件，撤销可恢复绑定。</summary>
    [Fact]
    public async Task DesignerShowsManualBuildFailureAndAllowsExplicitRecovery()
    {
        const string xml = "<Report><ReportPage><ReportTitleBand Height='30.24'><TableObject Name='Dynamic' Width='151.2' Height='30.24' ManualBuildEvent='Build'><TableRow Height='30.24'><TableCell Name='Cell1' Text='safe'/></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        DesignerState state = new(); await state.OpenTemplateAsync(xml, "manual.frx");
        var table = Assert.IsType<TableObject>(state.Report.Pages[0].Bands[0].Components[0]);
        Assert.Empty(await state.PreviewHtmlAsync()); Assert.Contains("ManualBuild", state.ErrorMessage); Assert.Single(table.ScriptEvents);
        state.UpdateComponentScriptEvent(table, "ManualBuild", ""); Assert.NotEmpty(await state.PreviewHtmlAsync());
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.Report.Pages[0].Bands[0].Components[0]);
        Assert.Contains(table.ScriptEvents, item => item.EventName == "ManualBuild"); Assert.Equal("Cell1", table.Rows[0].Cells[0].Name);
    }

    /// <summary>单元格剪贴板复制内容而不偷换目标身份，撤销也保留行/格名称。</summary>
    [Fact]
    public async Task CellContentClipboardPreservesTargetIdentity()
    {
        TableObject table = new() { Name = "Identity", Width = 60, Height = 8, Rows = [new() { Name = "Row1", Cells = [new() { Name = "CellA", Text = "source" }, new() { Name = "CellB", Text = "target" }] }] };
        DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.SelectTableCell(table, table.Rows[0].Cells[0]); state.CopySelection(); state.SelectTableCell(table, table.Rows[0].Cells[1]); state.PasteSelection();
        Assert.Equal("source", table.Rows[0].Cells[1].Text); Assert.Equal("CellB", table.Rows[0].Cells[1].Name); Assert.Equal("Row1", table.Rows[0].Name);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(new[] { "CellA", "CellB" }, table.Rows[0].Cells.Select(cell => cell.Name)); Assert.Equal("target", table.Rows[0].Cells[1].Text);
    }

    /// <summary>从完整样本恢复横向覆盖格时，恢复真实身份而不是生成相同名称的新对象。</summary>
    [Fact]
    public async Task SplitRestoresCoveredNativeNames()
    {
        await using FileStream input = File.OpenRead(Sample()); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new()); var table = Tables(report)[0];
        DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table); state.SelectTableCell(table, table.Rows[0].Cells[0]);
        Assert.True(state.SplitSelectedTableCell()); Assert.Equal(new[] { "Cell1", "Cell2", "Cell3", "Cell4" }, table.Rows[0].Cells.Select(cell => cell.Name));
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent);
        Assert.Equal(new[] { "Cell2", "Cell3" }, table.Rows[0].CoveredCells.Select(item => item.Cell.Name));
    }

    /// <summary>ManualBuild保护区分事件和空处理器，不能错误阻断普通BeforePrint或空绑定的静态表。</summary>
    [Theory]
    [InlineData("manualbuild", "Build", true)] [InlineData("BeforePrint", "Build", false)] [InlineData("ManualBuild", "", false)]
    public async Task RuntimeGuardOnlyRejectsActiveManualBuild(string eventName, string code, bool rejects)
    {
        TableObject table = new() { Name = "Guard", Width = 40, Height = 8, Rows = [new() { Cells = [new() { Text = "constant" }] }], ScriptEvents = [new() { EventName = eventName, Code = code }] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Height = 8, Components = [table] }] }] };
        if (rejects) await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, new()));
        else Assert.NotEmpty((await new ReportLayoutEngine().LayoutAsync(report, new())).Pages);
    }

    private static TableObject[] Tables(ReportDocument report) => report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>().ToArray();
    private static string Sample() => Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-official-table.frx");
}
