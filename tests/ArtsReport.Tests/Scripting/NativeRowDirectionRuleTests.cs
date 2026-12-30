using System.Data;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Tests.Scripting;

/// <summary>验证同一张表中双向文本逐行切换，不借用其他行、其他数据源或相邻单元格的方向。</summary>
public sealed class NativeRowDirectionRuleTests
{
    private const string Template = """
        <Report>
          <ScriptText><![CDATA[
          namespace FastReport { public class ReportScript {
            private void ApplyDirection(object sender, EventArgs e) {
              Caption.RightToLeft = ((Boolean)Report.GetColumnValue("Languages.Reverse")) == true;
              Sample.RightToLeft = Caption.RightToLeft;
            }
          } }
          ]]></ScriptText>
          <Dictionary><TableDataSource Name="Languages" ReferenceName="ds.Languages" Enabled="true">
            <Column Name="Reverse" DataType="System.Boolean"/>
            <Column Name="Value" DataType="System.String"/>
          </TableDataSource></Dictionary>
          <ReportPage Name="List">
            <DataBand Name="Row" Height="28" DataSource="Languages" BeforePrintEvent="ApplyDirection">
              <TextObject Name="Fixed" Text="LTR" Width="60" Height="20"/>
              <TextObject Name="Caption" Text="Name" Left="60" Width="100" Height="20" HorzAlign="Center"/>
              <TextObject Name="Sample" Text="[Languages.Value]" Left="160" Width="250" Height="20"/>
            </DataBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>阿拉伯文和希伯来文含数字片段时保持原文顺序；中间的普通行和空标记恢复从左向右。</summary>
    /// <returns>经原生解析、行数据准备和 HTML 输出的验证任务。</returns>
    [Fact]
    public async Task OnlySpecifiedCellsUseTheCurrentBooleanColumn()
    {
        using var report = new Report();
        await report.LoadContentAsync(Template, "directions.frx");
        using var data = new DataSet();
        var table = data.Tables.Add("Languages");
        table.Columns.Add("Reverse", typeof(bool));
        table.Columns.Add("Value", typeof(string));
        table.Rows.Add(true, "مرحبا 123");
        table.Rows.Add(false, "Hello");
        table.Rows.Add(true, "שלום 456");
        table.Rows.Add(DBNull.Value, "Last");
        report.RegisterData(data, "ds", true);
        var layout = await report.PrepareAsync();
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        Assert.All(components.Where(item => item.SourceName == "Fixed"),
            item => Assert.False(Assert.IsType<TextLayoutContent>(item.Content).RightToLeft));
        foreach (var target in new[] { "Caption", "Sample" })
            Assert.Equal(new[] { true, false, true, false }, components.Where(item => item.SourceName == target)
                .Select(item => Assert.IsType<TextLayoutContent>(item.Content).RightToLeft));
        Assert.Equal(new[] { "مرحبا 123", "Hello", "שלום 456", "Last" }, components.Where(item => item.SourceName == "Sample")
            .Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text));
        var result = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);
        Assert.Equal(5, html.Split("dir=\"rtl\"", StringSplitOptions.None).Length);
        Assert.Matches("text-align:center;white-space:[^;]+;direction:rtl;unicode-bidi:isolate;", html);
        Assert.Matches("text-align:right;white-space:[^;]+;direction:rtl;unicode-bidi:isolate;", html);
    }

    /// <summary>拒绝部分匹配、非布尔字段、错误订阅及无法确定对象的声明，不执行任何附加调用。</summary>
    /// <param name="source">模板中的原始记号。</param>
    /// <param name="replacement">破坏完整声明的替换内容。</param>
    /// <returns>核对受限解析结果的任务。</returns>
    [Theory]
    [InlineData("Languages.Reverse", "Languages.Value")]
    [InlineData("Languages.Reverse", "Other.Reverse")]
    [InlineData("BeforePrintEvent=\"ApplyDirection\"", "BeforePrintEvent=\"Missing\"")]
    [InlineData("Sample.RightToLeft", "Missing.RightToLeft")]
    [InlineData("= Caption.RightToLeft;", "= Caption.RightToLeft; Other();")]
    public async Task RejectsUnrelatedOrIncompleteDeclarations(string source, string replacement)
    {
        using var report = new Report();
        await report.LoadContentAsync(Template.Replace(source, replacement, StringComparison.Ordinal), "ignored.frx");
        Assert.Null(NativeRowDirectionRules.Create(report.Document));
    }
}
