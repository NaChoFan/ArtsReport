using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Layout;

/// <summary>验证双遍列表的动态带书签和组头计数，测试只执行内置表达式求值器。</summary>
public sealed class DoublePassListTests
{
    /// <summary>原生带级动态书签在重开后仍从目录前查，保留同带内先前的固定书签。</summary>
    /// <returns>严格读取、保存、重开和分页任务。</returns>
    [Fact]
    public async Task DataBandBookmarkResolvesForwardAndKeepsExistingTarget()
    {
        const string xml = """
            <Report DoublePass="true">
              <Dictionary><TableDataSource Name="Rows" Enabled="true"><Column Name="Name" DataType="System.String"/></TableDataSource></Dictionary>
              <ReportPage Name="Index"><DataBand Name="Entries" DataSource="Rows" Height="24">
                <TextObject Name="Link" Width="160" Height="20" Text="[Engine.GetBookmarkPage([Rows.Name])]"/>
              </DataBand></ReportPage>
              <ReportPage Name="Body"><DataBand Name="Sections" Height="36" DataSource="Rows" Bookmark="[Rows.Name]">
                <TextObject Name="Fixed" Width="30" Height="18" Bookmark="Existing" Text="*"/>
                <TextObject Name="Label" Width="200" Height="18" Top="18" Text="[Rows.Name]"/>
              </DataBand></ReportPage>
            </Report>
            """;
        var serializer = new FrxReportTemplateSerializer();
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var original = await serializer.ReadAsync(source, new() { RejectUnsupportedContent = true });
        using var saved = new MemoryStream();
        await serializer.WriteAsync(original, saved, new());
        saved.Position = 0;
        var report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var layout = await LayoutAsync(report, ["First", "Next"]);
        Assert.Equal(2, layout.Pages.Count);
        var entries = layout.Pages[0].Bands.SelectMany(band => band.Components);
        Assert.Equal(new[] { "2", "2" }, entries.Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text));
        var targets = layout.Pages[1].Bands.SelectMany(band => band.Components).Select(item => item.Bookmark);
        Assert.Equal(new string?[] { "Existing", "First", "Existing", "Next" }, targets);
    }

    /// <summary>只有绑定正确组尾和同一计数列表时才向组头提供变量，非组头位置不泄露计数。</summary>
    /// <param name="binding">组尾的实际事件名称。</param>
    /// <param name="expected">按输出顺序核对两组组头及尾部普通文本。</param>
    /// <returns>解析声明及执行两遍布局的异步任务。</returns>
    [Theory]
    [InlineData("Collect", "Items=2,Items=1,End=size")]
    [InlineData("Unbound", "Items=size,Items=size,End=size")]
    public async Task PairedCountIsLocalToTheMatchingHeader(string binding, string expected)
    {
        const string xml = """
            <Report DoublePass="true" ScriptLanguage="CSharp">
              <ScriptText><![CDATA[namespace FastReport { public class ReportScript {
                private int size;
                private List<int> counts = new List<int>();
                private void Show(object sender, EventArgs e) {
                  // 从一开始的当前组号。
                  int position = ((Int32)Report.GetVariableValue("Row#"));
                  if (Engine.FinalPass) size = counts[position - 1];
                }
                private void Collect(object sender, EventArgs e) {
                  int n = (int)Report.GetTotalValue("CountRows");
                  if (!Engine.FinalPass) counts.Add(n);
                }
              } }]]></ScriptText>
              <Dictionary>
                <TableDataSource Name="Rows" Enabled="true"><Column Name="Name" DataType="System.String"/></TableDataSource>
                <Total Name="CountRows" TotalType="Count" Evaluator="Detail" PrintOn="Tail"/>
              </Dictionary>
              <ReportPage Name="Page">
                <GroupHeaderBand Name="Head" Height="20" Condition="[Rows.Name]" BeforePrintEvent="Show">
                  <TextObject Name="Count" Width="160" Height="20" Text="Items=[size]"/>
                  <DataBand Name="Detail" DataSource="Rows" Height="18"/>
                  <GroupFooterBand Name="Tail" Height="16" BeforePrintEvent="BOUND"/>
                </GroupHeaderBand>
                <ReportSummaryBand Name="Summary" Height="20">
                  <TextObject Name="End" Width="160" Height="20" Text="End=[size]"/>
                </ReportSummaryBand>
              </ReportPage>
            </Report>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml.Replace("BOUND", binding, StringComparison.Ordinal)));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
        var layout = await LayoutAsync(report, ["A", "A", "B"]);
        var cells = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components);
        Assert.Equal(expected.Split(','), cells.Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text));
    }

    /// <summary>用固定输入逐行执行原生字段、书签和计数表达式，不提供脚本运行宿主。</summary>
    /// <param name="report">从独立原生样本读取的文档。</param>
    /// <param name="names">用于核对分组及书签的顺序记录。</param>
    /// <returns>完成双遍准备的布局文档。</returns>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, string[] names)
    {
        var context = new ReportExecutionContext();
        context.SetTable(new ReportDataTable("Rows", names.Select(name =>
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = name })).ToList()));
        var evaluator = new BasicReportExpressionEvaluator();
        return new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }
}
