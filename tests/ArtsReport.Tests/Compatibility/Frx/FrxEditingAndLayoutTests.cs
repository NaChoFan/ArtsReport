using System.Net;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>验证 FRX 编辑、字段运算、书签定位和分组行号。</summary>
public sealed class FrxEditingAndLayoutTests
{
    /// <summary>编辑原生文字、撤销、跨文档切换都要保留当前文档独有的插件、事件和字典扩展。</summary>
    /// <returns>真实设计器生成 FRX 并核对 XML 的任务。</returns>
    [Fact]
    public async Task EditPreservesNativeNodesWithoutLeakingIntoNextTemplate()
    {
        const string source = """
            <Report ReportInfo.Created="01/01/2023" ScriptLanguage="CSharp">
              <Dictionary><TableDataSource Name="Items" ReferenceName="Data.Items" Enabled="true"><Column Name="Id" DataType="System.Int32" /></TableDataSource></Dictionary>
              <ReportPage Name="Page"><DataBand Name="Rows" DataSource="Items">
                <TextObject Name="Label" Text="旧内容" MouseEnterEvent="OnEnter" Width="100" Height="20" />
                <Widget Name="Plugin"><Option Key="value" /></Widget>
              </DataBand></ReportPage>
            </Report>
            """;
        DesignerState state = new();
        await state.OpenTemplateAsync(source, "native.frx");
        Assert.Null(state.ErrorMessage);
        Assert.NotEmpty(state.ImportDiagnostics);
        var label = Assert.IsType<TextObject>(state.Report.Pages.Single().Bands.Single().Components.Single());
        label.Text = "新内容";
        var expected = XElement.Parse(source);
        expected.Descendants("TextObject").Single().SetAttributeValue("Text", label.Text);
        var saved = await state.SaveTemplateAsync("edited.frx");
        Assert.True(XNode.DeepEquals(expected, XElement.Parse(saved.TrimStart('\uFEFF'))), saved);
        label.Name = "NewLabel";
        expected.Descendants("TextObject").Single().SetAttributeValue("Name", label.Name);
        saved = await state.SaveTemplateAsync("renamed.frx");
        Assert.True(XNode.DeepEquals(expected, XElement.Parse(saved.TrimStart('\uFEFF'))), saved);
        Assert.DoesNotContain("Widget", await state.SaveJsonAsync());
        state.NewReport();
        Assert.DoesNotContain("Widget", await state.SaveTemplateAsync("other.frx"));
        await state.UndoAsync();
        Assert.Contains("Widget", await state.SaveTemplateAsync("old.frx"));
    }

    /// <summary>验证原生 C# 字段截取、字符串拼接、显式十进制转换和含连接符的总计名。输入内容不能作为表达式再执行。</summary>
    [Fact]
    public void FieldOperatorsUseValuesNotCode()
    {
        var evaluator = new BasicReportExpressionEvaluator();
        var options = new ExpressionEvaluationOptions();
        options.ExecutionContext.CurrentRow = new ReportDataRow(new Dictionary<string, object?>
            { ["Name"] = "AB", ["Title"] = "[Fields.Name]", ["Discount"] = 0.2m, ["Price"] = 50m });
        options.ExecutionContext.SetTotalValue("Sub-Total", 5m);
        Assert.Equal("A", evaluator.Evaluate("[[Fields.Name].Substring(0,1)]", options));
        Assert.Equal("AB [Fields.Name]", evaluator.Evaluate("""[Fields.Name] + " " + [Fields.Title]""", options));
        Assert.Equal(40m, evaluator.Evaluate("[Fields.Price]*(decimal)(1 - [Fields.Discount])", options));
        Assert.Equal(40m, evaluator.Evaluate("[Fields.Price]*(1 - (decimal)[Fields.Discount])", options));
        Assert.Equal(5m, evaluator.Evaluate("[Sub-Total]", options));
        Assert.Equal(1.05m, evaluator.Evaluate("[[Sub-Total] * 0.21]", options));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("[Unknown-Total] * 2", options));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("[Fields.Name].Substring(0,3)", options));
        Assert.Throws<ReportExpressionException>(() => evaluator.Evaluate("[Fields.Name].GetType()", options));
    }

    /// <summary>核对目录第一遍向前查找后续页面的动态书签，重用报表时不返回上次的结果。</summary>
    /// <returns>两次真实 HTML 输出任务。</returns>
    [Fact]
    public async Task ForwardBookmarkUsesPhysicalPage()
    {
        const string template = """
            <Report DoublePass="true">
              <ReportPage Name="Contents"><ReportTitleBand Name="Title" Height="36">
                <TextObject Name="Ref" Width="200" Height="25" Text="Target=[Engine.GetBookmarkPage(&quot;section&quot;)]" />
              </ReportTitleBand></ReportPage>
              <ReportPage Name="Detail"><ReportTitleBand Name="Header" Height="36">
                <TextObject Name="Link" Width="200" Height="25" Text="Chapter" Bookmark="section" />
              </ReportTitleBand></ReportPage>
            </Report>
            """;
        using var report = new Report();
        await report.LoadContentAsync(template, "toc.frx");
        Assert.Contains("Target=2", Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content));
        report.Document.Pages.RemoveAt(1);
        Assert.Contains("Target=0", Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content));
    }

    /// <summary>分栏报表按经过排序的组内顺序复位行号，绝对行号跨组累计。</summary>
    /// <returns>经过真实分组和预览输出后的文本检查任务。</returns>
    [Fact]
    public async Task GroupInitialAndRowNumbersAgree()
    {
        const string template = """
            <Report><Dictionary><TableDataSource Name="Items"><Column Name="Name" DataType="System.String" /></TableDataSource></Dictionary>
              <ReportPage Name="Page"><GroupHeaderBand Name="Group" Height="30" Condition="[Items.Name].Substring(0,1)">
                <TextObject Name="Caption" Width="200" Height="24" Text="Group=[[Items.Name].Substring(0,1)]" />
                <DataBand Name="Rows" Height="30" DataSource="Items" Columns.Count="2">
                  <Sort><Sort Expression="[Items.Name]" /></Sort>
                  <TextObject Name="Number" Width="200" Height="24" Text="[Items.Name]=[Row#]/[AbsRow#]" />
                </DataBand>
              </GroupHeaderBand></ReportPage>
            </Report>
            """;
        using var report = new Report();
        await report.LoadContentAsync(template, "groups.frx");
        report.RegisterJsonData("Items", """[{"Name":"B1"},{"Name":"A2"},{"Name":"A1"}]""");
        string html = WebUtility.HtmlDecode(Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content));
        foreach (string expected in new[] { "Group=A", "Group=B", "A1=1/1", "A2=2/2", "B1=1/3" })
            Assert.Contains(expected, html);
    }
}
