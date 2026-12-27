using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>通过真实 FRX 导入和基础表达式布局验证行归属，不依赖宿主或脚本。</summary>
public sealed class FrxRowContextTests
{
    /// <summary>尾带应按表读取本页实际输出的末行，既不能读首行，也不能读下一页或过滤前的最后一行。</summary>
    [Fact]
    public async Task FootersReadLastPrintedRowPerSourceAfterFilteringAndSorting()
    {
        const string body = """
            <PageHeaderBand Name="Top" Height="18.9"><TextObject Text="[Items.Value]"/></PageHeaderBand>
            <DataBand Name="Lines" Height="37.8" DataSource="Items" Filter="[Items.Value] &lt; 40">
              <Sort><Sort Expression="[Items.Value]"/></Sort>
              <TextObject Text="[Items.Value]"/>
            </DataBand>
            <ColumnFooterBand Name="Bottom" Height="18.9"><TextObject Text="x=[Items.Value]"/></ColumnFooterBand>
            <PageFooterBand Name="Page" Height="18.9"><TextObject Text="[Items.Value]"/><TextObject Text="[Other.Value]"/></PageFooterBand>
            """;
        var report = await LoadAsync(body, paperHeight: 56);
        var context = CreateContext(12.25m, 36.75m, 24.50m, 50m);
        var layout = await LayoutAsync(report, context);
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal([$"x={24.50m}", $"x={36.75m}"], Values(layout, "Bottom"));
        Assert.Equal([$"{24.50m}", "A", $"{36.75m}", "A"], Values(layout, "Page"));
        Assert.Equal([$"{12.25m}", $"{24.50m}", $"{36.75m}"], Values(layout, "Lines"));
        Assert.Null(context.CurrentRow);
        Assert.Null(context.CurrentDataSourceName);
        Assert.Null(context.FooterRows);
    }

    /// <summary>同一页有多个数据带时按各自游标取值，导入后另存仍保留表名，未输出的空表不借用同名列。</summary>
    [Fact]
    public async Task FootersRetainDistinctSourcesAcrossRoundTripAndEmptySecondRun()
    {
        var report = await LoadAsync("""
            <DataBand Name="Lines" Height="18.9" DataSource="Items"/>
            <DataBand Name="Names" Height="18.9" DataSource="Other"/>
            <PageFooterBand Name="End" Height="18.9">
              <TextObject Text="[Items.Value]"/><TextObject Text="[[Other.Value]]"/>
            </PageFooterBand>
            """);
        var serializer = new FrxReportTemplateSerializer();
        using var saved = new MemoryStream();
        await serializer.WriteAsync(report, saved, new ReportSaveOptions());
        saved.Position = 0;
        var restored = await serializer.ReadAsync(saved, new ReportLoadOptions());
        var context = CreateContext(9, 5);
        Assert.Equal(["5", "B"], Values(await LayoutAsync(restored, context), "End"));
        context.SetTable(new ReportDataTable("Other", []));
        Assert.Equal(["5", ""], Values(await LayoutAsync(restored, context), "End"));
    }

    /// <summary>组内嵌套表头随最内层分组重新开始，混排和独立双层引用均取本组首行。</summary>
    [Fact]
    public async Task NestedHeaderUsesFirstRowOfEachGroup()
    {
        var report = await LoadAsync("""
            <GroupHeaderBand Name="Group" Height="18.9" Condition="[Items.Key]">
              <TextObject Text="key=[[Items.Key]]"/>
              <DataBand Name="Lines" Height="18.9" DataSource="Items">
                <DataHeaderBand Name="Columns" Height="18.9" RepeatOnEveryPage="true">
                  <TextObject Text="[[Items.Value]]"/>
                </DataHeaderBand>
                <TextObject Text="[Items.Value]"/>
              </DataBand>
              <GroupFooterBand Name="End" Height="18.9"><TextObject Text="[[Items.Value]]"/></GroupFooterBand>
            </GroupHeaderBand>
            """);
        var layout = await LayoutAsync(report, CreateContext(1, 2, 3));
        Assert.Equal(["key=0", "key=1"], Values(layout, "Group"));
        Assert.Equal(["1", "3"], Values(layout, "Columns"));
        Assert.Equal(["2", "3"], Values(layout, "End"));
        Assert.Equal(["Group", "Columns", "Lines", "Lines", "End", "Group", "Columns", "Lines", "End"],
            Assert.Single(layout.Pages).Bands.Select(band => band.SourceName));
    }

    /// <summary>只用于划分记录的无高度空组头不占正文。两张表头和三行数据能容纳在一页，保留显式留白。</summary>
    [Fact]
    public async Task GroupWithoutHeightOrObjectsDoesNotInsertBlankSpace()
    {
        var report = await LoadAsync("""
            <GroupHeaderBand Name="Group" Condition="[Items.Key]">
              <DataBand Name="Lines" Height="37.8" DataSource="Items">
                <DataHeaderBand Name="Columns" Height="47.25"><TextObject Text="[[Items.Key]]"/></DataHeaderBand>
                <TextObject Text="[Items.Value]"/>
              </DataBand>
            </GroupHeaderBand>
            """, paperHeight: 80);
        var context = CreateContext(1, 2, 3);
        var page = Assert.Single((await LayoutAsync(report, context)).Pages);
        var headers = page.Bands.Where(band => band.SourceName == "Columns").ToArray();
        Assert.Equal(2, headers.Length);
        Assert.Equal(32.5, headers[1].Bounds.Top - headers[0].Bounds.Top, 4);
        report.Pages[0].Bands[0].Height = 10;
        Assert.Equal(2, (await LayoutAsync(report, context)).Pages.Count);
    }

    /// <summary>报表日期在同次准备的各行和双遍间一致，保留日期类型并沿用原生格式。</summary>
    [Fact]
    public async Task DateUsesTheSameTimestampForInlineAndTypedExpressions()
    {
        var report = await LoadAsync("""
            <DataBand Name="Lines" Height="18.9" DataSource="Items">
              <TextObject Text="[Date]" Format="Date" Format.Format="yyyy-MM-dd"/>
              <TextObject Text="d=[Date]" Format="Date" Format.Format="yyyy-MM-dd"/>
            </DataBand>
            """);
        report.DoublePass = true;
        var context = CreateContext(1, 2);
        context.ReportDate = new DateTime(2025, 12, 18, 9, 10, 11);
        var layout = await LayoutAsync(report, context);
        var values = layout.Pages.Single().Bands.SelectMany(band => band.Components)
            .Select(component => Assert.IsType<TextLayoutContent>(component.Content)).ToArray();
        DateTime date = Assert.IsType<DateTime>(values[0].DateTimeValue);
        Assert.Equal(context.ReportDate, date);
        Assert.Equal(date, values[2].DateTimeValue);
        string display = date.ToString("yyyy-MM-dd");
        Assert.Equal([display, "d=" + display, display, "d=" + display], Values(layout, "Lines"));
    }

    /// <summary>内部目标页只在引用处逐行展开，保留分栏、无关主页和父行，不能通过隐藏页面丢弃明细。</summary>
    [Fact]
    public async Task InternalPageExpandsRowsInColumnsWithoutExtraPhysicalPages()
    {
        var report = await LoadAsync("""
            <DataBand Name="Parent" Height="18.9" DataSource="Other" MaxRows="1">
              <SubreportObject Name="Child" ReportPage="Details" Width="75.6" Height="18.9"/>
              <TextObject Text="[Other.Value]"/>
            </DataBand>
            """, pages: """
            <ReportPage Name="Details">
              <DataBand Name="Lines" Height="37.8" DataSource="Items" Columns.Count="2" Columns.Width="113.4">
                <TextObject Width="75.6" Height="18.9" Text="[Items.Value]"/>
              </DataBand>
            </ReportPage>
            <ReportPage Name="Appendix"><DataBand Name="Notes" Height="18.9"><TextObject Text="end"/></DataBand></ReportPage>
            """);
        var layout = await LayoutAsync(report, CreateContext(1, 2, 3));
        Assert.Equal(3, report.Pages.Count);
        Assert.All(report.Pages, page => Assert.True(page.Visible));
        Assert.Equal(2, layout.Pages.Count);
        var parent = Assert.Single(layout.Pages[0].Bands);
        Assert.Equal("A", Assert.IsType<TextLayoutContent>(parent.Components[1].Content).Text);
        var children = Assert.IsType<SubreportLayoutContent>(parent.Components[0].Content).ExpandedComponents;
        Assert.Equal(["1", "2", "3"], children.Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text));
        Assert.Equal(30, children[1].Bounds.Left, 4);
        Assert.Equal(10, children[2].Bounds.Top, 4);
        Assert.True(parent.Bounds.Height >= children[2].Bounds.Bottom);
        Assert.Equal(["end"], Values(layout, "Notes"));
    }

    /// <summary>在第二页内联定位子页时保留外层页码和父记录，结束后恢复宿主选项与上下文。</summary>
    [Fact]
    public async Task InternalPageKeepsParentPageNumberAndRestoresOptions()
    {
        var report = await LoadAsync("""
            <DataBand Name="Parent" Height="75.6" DataSource="Other">
              <SubreportObject Name="Child" ReportPage="Details" Width="113.4" Height="18.9"/>
              <TextObject Text="[Other.Value]"/>
            </DataBand>
            """, paperHeight: 48, pages: """
            <ReportPage Name="Details">
              <DataBand Name="Lines" Height="18.9" DataSource="Items">
                <TextObject Text="[Page#]/[Items.Value]"/>
              </DataBand>
            </ReportPage>
            """);
        var evaluator = new BasicReportExpressionEvaluator();
        var options = new ReportLayoutOptions
        {
            ExecutionContext = CreateContext(7, 8),
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        Assert.Equal(2, layout.Pages.Count);
        var parent = Assert.Single(layout.Pages[1].Bands);
        var nested = Assert.IsType<SubreportLayoutContent>(parent.Components[0].Content);
        Assert.Equal(["2/7", "2/8"], nested.ExpandedComponents.Select(child => Assert.IsType<TextLayoutContent>(child.Content).Text));
        Assert.Equal("B", Assert.IsType<TextLayoutContent>(parent.Components[1].Content).Text);
        Assert.Null(options.ResolveSubreport);
        Assert.Null(options.ExecutionContext.CurrentRow);
        Assert.Null(options.ExecutionContext.FooterRows);
    }

    /// <summary>构建两个含同名列的独立数据表，主表每两行构成一组。</summary>
    /// <param name="values">按输入次序登记的主表数值。</param>
    /// <returns>只含本次测试数据的执行上下文。</returns>
    private static ReportExecutionContext CreateContext(params decimal[] values)
    {
        var context = new ReportExecutionContext();
        context.SetTable(new ReportDataTable("Items", values.Select((value, index) =>
            new ReportDataRow(new Dictionary<string, object?> { ["Value"] = value, ["Key"] = index / 2 }))));
        context.SetTable(new ReportDataTable("Other", new[] { "A", "B" }.Select(value =>
            new ReportDataRow(new Dictionary<string, object?> { ["Value"] = value }))));
        return context;
    }

    /// <summary>从内存读取小型模板，保持与正式 FRX 导入相同的字段归属规则。</summary>
    /// <param name="body">主页的带定义。</param>
    /// <param name="paperHeight">纸高，单位毫米。</param>
    /// <param name="pages">同一文档内的其他页面。</param>
    /// <returns>读取后的统一报表模型。</returns>
    private static async Task<ReportDocument> LoadAsync(string body, int paperHeight = 297, string pages = "")
    {
        string template = $"""
            <Report>
              <Dictionary>
                <TableDataSource Name="Items" Enabled="true"><Column Name="Value" DataType="System.Decimal"/><Column Name="Key" DataType="System.Int32"/></TableDataSource>
                <TableDataSource Name="Other" Enabled="true"><Column Name="Value" DataType="System.String"/></TableDataSource>
              </Dictionary>
              <ReportPage Name="Main" PaperHeight="{paperHeight}" TopMargin="10" BottomMargin="10">{body}</ReportPage>
              {pages}
            </Report>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(template));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new ReportLoadOptions());
    }

    /// <summary>仅使用基础表达式求值器进行完整分页。</summary>
    /// <param name="report">测试报表。</param>
    /// <param name="context">当前测试的数据和行状态。</param>
    /// <returns>包含已求值组件的布局。</returns>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, ReportExecutionContext context)
    {
        var evaluator = new BasicReportExpressionEvaluator();
        return new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            ExecutionContext = context,
            ResolveSubreport = report.ResolveSubreport,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }

    /// <summary>依物理页顺序取出指定带中全部文本组件的显示值。</summary>
    /// <param name="layout">已分页的文档。</param>
    /// <param name="name">模板带名。</param>
    /// <returns>带内显示值，保留空串及重复项。</returns>
    private static string[] Values(ReportLayoutDocument layout, string name) => layout.Pages.SelectMany(page => page.Bands)
        .Where(band => band.SourceName == name).SelectMany(band => band.Components)
        .Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();
}
