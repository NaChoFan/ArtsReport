using System.Data;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Tests.Scripting;

/// <summary>合成双面清单覆盖子带位置、实际行分页、交替方向和拒绝非声明式语句。全程不加载脚本会话。</summary>
public sealed class NativePageBandRuleTests
{
    private const string Sample = """
        <Report>
          <ScriptText><![CDATA[
            namespace FastReport {
              public class ReportScript {
                private void SelectSide(object source, EventArgs args) {
                  int p = (int)Report.GetVariableValue("Page");
                  object raw = Report.GetColumnValue("Flags.Mode");
                  int mode = 0;
                  int.TryParse(raw.ToString(), out mode);
                  int flip = 0;
                  if (mode == 0) { flip = 1; } else { flip = 0; }
                  if (flip == 1) {
                    if ((p % 2 == 1) || (p == 1)) { Offset.Visible = false; End.Visible = true; }
                    else { Offset.Visible = true; End.Visible = false; }
                  } else {
                    if ((p % 2 == 1) || (p == 1)) { Offset.Visible = true; End.Visible = false; }
                    else { Offset.Visible = false; End.Visible = true; }
                  }
                }
                int count = 0;
                const int Cap = 2;
                private void NextRow(object sender, EventArgs e) {
                  if (count >= Cap) { Engine.StartNewPage(); count = 0; }
                  count++;
                }
              }
            }
          ]]></ScriptText>
          <Dictionary>
            <TableDataSource Name="Flags" ReferenceName="Flags" Enabled="true"><Column Name="Mode" DataType="System.Int32"/></TableDataSource>
            <TableDataSource Name="Rows" ReferenceName="Rows" Enabled="true"><Column Name="Item" DataType="System.Int32"/></TableDataSource>
          </Dictionary>
          <ReportPage Name="Main" TopMargin="0" BottomMargin="0">
            <PageHeaderBand Name="Header">
              <ChildBand Name="Spacer" Height="18.9">
                <ChildBand Name="Offset" Height="75.6" Visible="false" BeforePrintEvent="SelectSide"/>
              </ChildBand>
            </PageHeaderBand>
            <DataBand Name="Body" DataSource="Rows" BeforePrintEvent="NextRow" Height="37.8">
              <TextObject Name="Value" Text="[Rows.Item]" Width="95" Height="20" TextFill.Color="Red"/>
            </DataBand>
            <PageFooterBand Name="Footer" Visible="false"><ChildBand Name="End" Height="37.8"/></PageFooterBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>验证两种起始方向、固定换页间隔、末页余行和重复准备均不改动模板可见性。</summary>
    /// <param name="start">方向字段的测试值。</param>
    /// <param name="first">首页首行的毫米纵坐标。</param>
    /// <param name="second">次页首行的毫米纵坐标。</param>
    [Theory]
    [InlineData(0, 5, 25)]
    [InlineData(1, 25, 5)]
    public async Task AlternatePagesRespectSourceAndRowInterval(int start, double first, double second)
    {
        using Report report = new();
        await report.LoadContentAsync(Sample, "Sides.frx");
        using DataTable flags = new("Flags");
        flags.Columns.Add("Mode", typeof(int));
        flags.Rows.Add(start);
        using DataTable rows = new("Rows");
        rows.Columns.Add("Item", typeof(int));
        for (int i = 0; i < 5; i++) rows.Rows.Add(i);
        report.RegisterData(flags, flags.TableName);
        report.RegisterData(rows, rows.TableName);
        for (int pass = 0; pass < 2; pass++)
        {
            var pages = (await report.PrepareAsync()).Pages;
            Assert.Equal(3, pages.Count);
            Assert.Equal(new[] { 2, 2, 1 }, pages.Select(p => p.Bands.Count(b => b.SourceName == "Body")));
            Assert.Equal(new[] { first, second, first }, pages.Select(p => Math.Round(p.Bands.First(b => b.SourceName == "Body").Bounds.Top, 3)));
            Assert.Equal(start == 0, pages[0].Bands.Any(b => b.SourceName == "End"));
            Assert.Equal(start != 0, pages[1].Bands.Any(b => b.SourceName == "End"));
            var page = report.Document.Pages.Single();
            Assert.False(page.Bands.Single(b => b.Name == "Offset").Visible);
            Assert.Equal("#ff0000", page.Bands.Single(b => b.Name == "Body").Components.Single().Foreground);
        }
    }

    /// <summary>未知调用、字段不匹配、未绑定处理器及非法分页次数均须拒绝整套规则。</summary>
    /// <param name="source">待替换的有效声明片段。</param>
    /// <param name="replacement">未支持或冲突的声明。</param>
    [Theory]
    [InlineData("count++;", "count++; RunUnknown();")]
    [InlineData("Flags.Mode", "Flags.Secret")]
    [InlineData("SelectSide(object", "OtherHandler(object")]
    [InlineData("Cap = 2", "Cap = 0")]
    [InlineData("Offset.Visible = false;", "Unknown.Visible = false;")]
    public async Task UnsupportedClausesDoNotPartiallyMatch(string source, string replacement)
    {
        using Report report = new();
        await report.LoadContentAsync(Sample.Replace(source, replacement, StringComparison.Ordinal), "Sides.frx");
        var context = new ReportExecutionContext();
        context.SetTable(new ReportDataTable("Flags", [new(new Dictionary<string, object?> { ["Mode"] = 1 })]));
        Assert.Null(NativePageBandRules.Create(report.Document, context));
    }
}
