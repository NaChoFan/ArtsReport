using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Layout;

/// <summary>验证原生组键、页面栏位和当前父行三个独立的记录边界，避免分页重复或跨供应商重复明细。</summary>
public sealed class GroupAndColumnFlowTests
{
    /// <summary>仅当双遍事件与计数汇总完整匹配时按组大小排序。同数量按次键排序，不执行用户脚本。</summary>
    /// <param name="bound">将组尾绑定到实际声明，或改为不存在的方法以验证常规排序。</param>
    /// <param name="expected">按物理输出顺序排列的名称。</param>
    /// <returns>最小模板解析和布局任务。</returns>
    [Theory]
    [InlineData("Collect", "Bee,Bow,Ace,Cat")]
    [InlineData("Other", "Ace,Bee,Bow,Cat")]
    public async Task GroupCountSortRequiresMatchingFooterAndPreservesSecondaryOrder(string bound, string expected)
    {
        var xml = """
            <Report DoublePass="true" ScriptLanguage="CSharp">
              <ScriptText>namespace FastReport { public class ReportScript {
                private Hashtable sizes = new Hashtable();
                private void Collect(object sender, EventArgs e) {
                  if (Engine.FirstPass) {
                    string letter = ((String)Report.GetColumnValue("Rows.Name")).Substring(0,1);
                    int size = Report.GetTotalValue("Size");
                    sizes.Add(letter, size);
                  }
                }
                private object Rank() {
                  if (Engine.FinalPass) {
                    string key = ((String)Report.GetColumnValue("Rows.Name")).Substring(0,1);
                    return sizes[key];
                  }
                  return 0;
                }
              } }</ScriptText>
              <Dictionary>
                <TableDataSource Name="Rows" Enabled="true"><Column Name="Name" DataType="System.String"/></TableDataSource>
                <Total Name="Size" TotalType="Count" Evaluator="Items" PrintOn="EndGroup"/>
              </Dictionary>
              <ReportPage Name="Main">
                <GroupHeaderBand Name="Letters" Height="18.9" Condition="[Rows.Name].Substring(0,1)" SortOrder="None">
                  <DataBand Name="Items" DataSource="Rows" Height="18.9">
                    <TextObject Name="Item" Width="120" Height="18.9" Text="[Rows.Name]"/>
                    <Sort><Sort Expression="Rank()" Descending="true"/><Sort Expression="[Rows.Name]"/></Sort>
                  </DataBand>
                  <GroupFooterBand Name="EndGroup" Height="18.9" BeforePrintEvent="BOUND"/>
                </GroupHeaderBand>
              </ReportPage>
            </Report>
            """;
        var report = await ReadAsync(xml.Replace("BOUND", bound, StringComparison.Ordinal));
        var layout = await LayoutAsync(report, new ReportDataTable("Rows",
            [Row(1, "Cat"), Row(2, "Bow"), Row(3, "Ace"), Row(4, "Bee")]));
        Assert.Equal(expected.Split(','), Components(layout).Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text));
    }

    /// <summary>虚拟父记录与带数据源的分组明细交替排版，大纲保留分组标题与记录位置。</summary>
    /// <returns>使用两组乱序数据的实际布局结果。</returns>
    [Fact]
    public async Task VirtualParentRepeatsEachIndependentGroupAndItsOutline()
    {
        var report = await ReadAsync("""
            <Report><Dictionary><TableDataSource Name="Rows" Enabled="true">
              <Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/>
            </TableDataSource></Dictionary>
            <ReportPage Name="First"><DataBand Name="Outer" RowCount="2" Height="18.9">
              <TextObject Name="Label" Width="50" Height="18.9" Text="start"/>
              <GroupHeaderBand Name="ByName" Height="18.9" Condition="[Rows.Name]" OutlineExpression="[Rows.Name]">
                <DataBand Name="Inner" DataSource="Rows" Height="18.9" OutlineExpression="[Rows.Id]">
                  <TextObject Name="Item" Width="50" Height="18.9" Text="[Rows.Id]"/>
                </DataBand>
              </GroupHeaderBand>
            </DataBand></ReportPage></Report>
            """);
        var layout = await LayoutAsync(report, new ReportDataTable("Rows", [Row(1, "B"), Row(2, "A")]));
        Assert.Equal(new[] { "start", "2", "1", "start", "2", "1" },
            Components(layout).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.Equal(new[] { "A", "B", "A", "B" }, layout.Outlines.Select(node => node.Text));
        Assert.Equal("2", Assert.Single(layout.Outlines[0].Children).Text);
    }

    /// <summary>通过乱序且交错的组键核对 FRX 默认升序和显式方向；数据带的降序仅在组键相同时生效。</summary>
    /// <param name="attribute">原生组头可选的 SortOrder 属性。</param>
    /// <param name="direction">重新打开后应保持的排序语义。</param>
    /// <param name="expected">按组头及数据行输出的各条文本。</param>
    /// <returns>读取、保存、重开与布局验证任务。</returns>
    [Theory]
    [InlineData("", ReportSortDirection.Ascending, "A,4,2,B,3,1")]
    [InlineData("SortOrder='Descending'", ReportSortDirection.Descending, "B,3,1,A,4,2")]
    [InlineData("SortOrder='None'", ReportSortDirection.None, "A,4,B,3,A,2,B,1")]
    public async Task NativeGroupsTakePriorityOverRowSorts(string attribute, ReportSortDirection direction, string expected)
    {
        var report = await ReopenAsync(await ReadAsync($"""
            <Report><Dictionary><TableDataSource Name="Rows" Enabled="true">
              <Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/>
            </TableDataSource></Dictionary>
            <ReportPage Name="First"><GroupHeaderBand Name="Group" Condition="[Rows.Name]" {attribute} Height="18.9">
              <TextObject Name="Key" Width="56.7" Height="18.9" Text="[Rows.Name]"/>
              <DataBand Name="Details" DataSource="Rows" Height="18.9">
                <TextObject Name="Value" Width="56.7" Height="18.9" Text="[Rows.Id]"/>
                <Sort><Sort Expression="[Rows.Id]" Descending="true"/></Sort>
              </DataBand>
            </GroupHeaderBand></ReportPage></Report>
            """));
        Assert.Equal(direction, report.Pages.Single().Bands.Single(band => band.Kind == ReportBandKind.GroupHeader).GroupSortOrder);
        var rows = new[] { Row(1, "B"), Row(2, "A"), Row(3, "B"), Row(4, "A") };
        var layout = await LayoutAsync(report, new ReportDataTable("Rows", rows));
        Assert.Equal(expected.Split(','), Components(layout).Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.Equal(1, rows[0].Get("Id"));
    }

    /// <summary>页面栏位按毫米读取，列间留空而非挤紧。最后一栏填满时下一页从第一栏开始。</summary>
    /// <returns>核对实际分页和每条记录的纸面坐标。</returns>
    [Fact]
    public async Task PageColumnsUsePaperMillimetersAndFillDownFirst()
    {
        var report = await ReopenAsync(await ReadAsync("""
            <Report><ReportPage Name="Page" PaperWidth="110" PaperHeight="41"
                LeftMargin="5" RightMargin="5" TopMargin="5" BottomMargin="5"
                Columns.Count="2" Columns.Width="45" Columns.Positions="0,55">
              <DataBand Name="Labels" Height="37.8" RowCount="7">
                <TextObject Name="Cell" Width="56.7" Height="18.9" Text="X"/>
              </DataBand>
            </ReportPage></Report>
            """));
        var settings = report.Pages.Single().Settings;
        Assert.Equal(2, settings.ColumnCount);
        Assert.Equal(45, settings.ColumnWidth);
        Assert.Equal(new[] { 0d, 55d }, settings.ColumnPositions);
        var layout = await LayoutAsync(report);
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal(new[] { 5d, 5d, 5d, 60d, 60d, 60d, 5d }, Components(layout).Select(item => Math.Round(item.Bounds.Left, 3)));
        Assert.Equal(new[] { 5d, 15d, 25d, 5d, 15d, 25d, 5d }, Components(layout).Select(item => Math.Round(item.Bounds.Top, 3)));
    }

    /// <summary>从空白设计页提交和撤销一次完整分栏；不完整或重叠的草稿均不能污染页面和撤销栈。</summary>
    /// <returns>撤销和重做后核对模板状态。</returns>
    [Fact]
    public async Task BlankPageCanApplyAndUndoValidatedColumnSettings()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        var page = Assert.Single(state.Report.Pages);
        Assert.Null(state.SetPageColumns(page, 2, 90, "0,95"));
        Assert.NotNull(state.SetPageColumns(page, 2, 90, "0"));
        Assert.NotNull(state.SetPageColumns(page, 2, 90, "0,50"));
        Assert.NotNull(state.SetPageColumns(page, 2, 90, "0,NaN"));
        Assert.NotNull(state.SetPageColumns(page, 2, 90, "0,120"));
        Assert.Equal(new[] { 0d, 95d }, page.Settings.ColumnPositions);
        await state.UndoAsync();
        Assert.Equal(1, state.Report.Pages.Single().Settings.ColumnCount);
        await state.RedoAsync();
        Assert.Equal(2, state.Report.Pages.Single().Settings.ColumnCount);
        Assert.Equal(new[] { 0d, 95d }, state.Report.Pages.Single().Settings.ColumnPositions);
    }

    /// <summary>内嵌页随父行打印时只展示对应商品。关闭时保留原独立子页的全部商品，禁用关联不可意外输出其他父行的数据。</summary>
    /// <param name="onParent">子报表是否关联当前父行。</param>
    /// <param name="enabled">数据字典是否启用该关系。</param>
    /// <param name="first">第一条主记录应展示的商品编号。</param>
    /// <param name="second">第二条主记录应展示的商品编号。</param>
    /// <returns>重新打开原生 FRX 后检查子报表的真实展开项。</returns>
    [Theory]
    [InlineData(true, true, "AC", "B")]
    [InlineData(false, true, "ABCD", "ABCD")]
    [InlineData(true, false, "", "")]
    public async Task SubreportUsesOnlyTheCurrentParentRows(bool onParent, bool enabled, string first, string second)
    {
        var report = await ReopenAsync(await ReadAsync($"""
            <Report><Dictionary>
              <TableDataSource Name="Vendors" Enabled="true"><Column Name="Id" DataType="System.Int32"/></TableDataSource>
              <TableDataSource Name="Items" Enabled="true"><Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/></TableDataSource>
              <Relation Name="VendorItems" ParentDataSource="Vendors" ChildDataSource="Items" ParentColumns="Id" ChildColumns="Id" Enabled="{enabled}"/>
            </Dictionary>
            <ReportPage Name="Main"><DataBand Name="Vendor" Height="75.6" DataSource="Vendors">
              <SubreportObject Name="Sub" Width="150" Height="37.8" ReportPage="Products" PrintOnParent="{onParent}"/>
            </DataBand></ReportPage>
            <ReportPage Name="Products"><DataBand Name="Product" Height="18.9" DataSource="Items">
              <TextObject Name="ItemName" Width="56.7" Height="18.9" Text="[Items.Name]"/>
            </DataBand></ReportPage></Report>
            """));
        Assert.Equal(onParent, Assert.IsType<SubreportObject>(report.Pages[0].Bands.Single().Components.Single()).PrintOnParent);
        var layout = await LayoutAsync(report,
            new ReportDataTable("Vendors", new[] { Row(1, "First"), Row(2, "Second") }),
            new ReportDataTable("Items", new[] { Row(1, "A"), Row(2, "B"), Row(1, "C"), Row(4, "D") }));
        var actual = Components(layout).Select(component => string.Concat(
            Assert.IsType<SubreportLayoutContent>(component.Content).ExpandedComponents
                .Select(child => Assert.IsType<TextLayoutContent>(child.Content).Text)));
        Assert.Equal(new[] { first, second }, actual);
    }

    /// <summary>首个组头与续页都展示子带标题，只有续页显示重复标记。五行明细不可被误计为五个标题。</summary>
    /// <returns>原生模板重开和分页结果的验证任务。</returns>
    [Fact]
    public async Task RepeatedGroupIncludesChildAndLimitsContinuationLabel()
    {
        var report = await ReopenAsync(await ReadAsync("""
            <Report><Dictionary><TableDataSource Name="Rows" Enabled="true">
              <Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/>
            </TableDataSource></Dictionary>
            <ReportPage Name="First" PaperHeight="46" TopMargin="10" BottomMargin="10">
              <GroupHeaderBand Name="Group" Condition="[Rows.Name]" Height="18.9" RepeatOnEveryPage="true" KeepWithData="true">
                <TextObject Name="Continued" Width="56.7" Height="18.9" Text="more" PrintOn="RepeatedBand"/>
                <ChildBand Name="Heading" Height="18.9">
                  <TextObject Name="Key" Width="56.7" Height="18.9" Text="ID"/>
                </ChildBand>
                <DataBand Name="Details" Height="18.9" DataSource="Rows">
                  <TextObject Name="Number" Width="56.7" Height="18.9" Text="[Rows.Id]"/>
                </DataBand>
              </GroupHeaderBand>
            </ReportPage></Report>
            """));
        var layout = await LayoutAsync(report, new ReportDataTable("Rows", Enumerable.Range(1, 5).Select(id => Row(id, "A")).ToArray()));
        Assert.Equal(2, layout.Pages.Count);
        foreach (var page in layout.Pages)
        {
            Assert.Equal("Group", page.Bands[0].SourceName);
            Assert.Equal("Heading", page.Bands[1].SourceName);
            Assert.Equal(page != layout.Pages[0], Assert.Single(page.Bands[0].Components).IsVisible);
        }
        Assert.Equal(5, layout.Pages.Sum(page => page.Bands.Count(band => band.Kind == ReportBandKind.Data)));
    }

    /// <summary>横向分栏在页末的空间只够两行时，组头及五条记录应整体移到能放下三行的新页。</summary>
    /// <returns>读取原生组头及双栏明细后检查物理页和行坐标。</returns>
    [Fact]
    public async Task AcrossColumnsKeepTheirWholeGridWithHeader()
    {
        var report = await ReadAsync("""
            <Report><Dictionary><TableDataSource Name="Rows" Enabled="true">
              <Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/>
            </TableDataSource></Dictionary>
            <ReportPage Name="First" PaperHeight="46" TopMargin="10" BottomMargin="10">
              <ReportTitleBand Name="Title" Height="37.8"/>
              <GroupHeaderBand Name="Group" Condition="[Rows.Name]" Height="18.9" KeepWithData="true">
                <DataBand Name="Details" Height="18.9" DataSource="Rows" Columns.Count="2">
                  <TextObject Name="Number" Width="56.7" Height="18.9" Text="[Rows.Id]"/>
                </DataBand>
              </GroupHeaderBand>
            </ReportPage></Report>
            """);
        var layout = await LayoutAsync(report, new ReportDataTable("Rows", Enumerable.Range(1, 5).Select(id => Row(id, "A")).ToArray()));
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal("Title", Assert.Single(layout.Pages[0].Bands).SourceName);
        Assert.Equal("Group", layout.Pages[1].Bands[0].SourceName);
        Assert.Equal(3, layout.Pages[1].Bands.Skip(1).Select(band => band.Bounds.Top).Distinct().Count());
    }

    /// <summary>页末刚好容纳所有商品但放不下小计时，末条商品必须随小计进入下一页。</summary>
    /// <returns>原生主从模板在启用数据尾同页约束后的物理分页验证任务。</returns>
    [Fact]
    public async Task DetailFooterKeepsItsFinalRow()
    {
        var report = await ReadAsync("""
            <Report><Dictionary>
              <TableDataSource Name="Orders" Enabled="true"><Column Name="Id" DataType="System.Int32"/></TableDataSource>
              <TableDataSource Name="Items" Enabled="true"><Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/></TableDataSource>
              <Relation Name="OrderItems" ParentDataSource="Orders" ChildDataSource="Items" ParentColumns="Id" ChildColumns="Id" Enabled="true"/>
            </Dictionary>
            <ReportPage Name="First" PaperHeight="41" TopMargin="10" BottomMargin="10">
              <DataBand Name="Order" Height="18.9" DataSource="Orders">
                <DataBand Name="Item" Height="18.9" DataSource="Items">
                  <TextObject Name="Product" Width="56.7" Height="18.9" Text="[Items.Name]"/>
                  <DataFooterBand Name="Subtotal" Height="18.9" KeepWithData="true"/>
                </DataBand>
              </DataBand>
            </ReportPage></Report>
            """);
        var layout = await LayoutAsync(report,
            new ReportDataTable("Orders", new[] { Row(1, "Order") }),
            new ReportDataTable("Items", new[] { Row(1, "A"), Row(1, "B"), Row(1, "C") }));
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal(["Item", "Subtotal"], layout.Pages[1].Bands.Select(band => band.SourceName).ToArray());
        Assert.Equal("C", Assert.IsType<TextLayoutContent>(Assert.Single(layout.Pages[1].Bands[0].Components).Content).Text);
    }

    /// <summary>创建不依赖外部数据库的原始数据记录。</summary>
    /// <param name="id">记录主键或父级标识。</param>
    /// <param name="name">组名或子项文本。</param>
    /// <returns>含编号和文本的记录。</returns>
    private static ReportDataRow Row(int id, string name)
    {
        var row = new ReportDataRow();
        row.Set("Id", id);
        row.Set("Name", name);
        return row;
    }

    /// <summary>按物理页、报表带和组件顺序枚举实际内容。</summary>
    /// <param name="layout">已经完成分页的文档。</param>
    /// <returns>所有顶层组件。</returns>
    private static IEnumerable<LayoutComponent> Components(ReportLayoutDocument layout) =>
        layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components);

    /// <summary>使用共享表达式引擎解析字段并执行实际分页。</summary>
    /// <param name="report">待排版模板。</param>
    /// <param name="tables">当前测试提供的独立数据。</param>
    /// <returns>分页结果。</returns>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, params ReportDataTable[] tables)
    {
        var context = new ReportExecutionContext();
        foreach (var table in tables) context.SetTable(table);
        BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }

    /// <summary>解析本测试构造的最小原生模板，任何未支持内容都视为失败。</summary>
    /// <param name="xml">待验证的原生 XML。</param>
    /// <returns>读取的模型。</returns>
    private static async Task<ReportDocument> ReadAsync(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }

    /// <summary>经由 FRX 写回并重新读入，确保编辑后仍保留所有运行设置。</summary>
    /// <param name="report">原始内存模型。</param>
    /// <returns>保存后重新读取的模型。</returns>
    private static async Task<ReportDocument> ReopenAsync(ReportDocument report)
    {
        using var stream = new MemoryStream();
        var serializer = new FrxReportTemplateSerializer();
        await serializer.WriteAsync(report, stream, new());
        stream.Position = 0;
        return await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}
