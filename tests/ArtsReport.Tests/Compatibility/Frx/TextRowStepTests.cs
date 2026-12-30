using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>验证从空白文本或固定事件建立的横向位移，与模板重开、双遍排版和实际分页的一致性。</summary>
public sealed class TextRowStepTests
{
    private const string Native = """
        <Report DoublePass="true" ScriptLanguage="CSharp">
          <ScriptText>using System;
          namespace FastReport { public class ReportScript {
            private int position = 42;
            private void MoveLabel(object sender, EventArgs e) {
              Label.Left = position;
              position -= 6;
            }
          } }</ScriptText>
          <Styles><Style Name="Alternate" Fill.Color="120, 25, 36"/></Styles>
          <ReportPage Name="Sheet">
            <DataBand Name="List" Height="37.8" RowCount="4">
              <TextObject Name="Label" Left="72" Width="60" Height="22" Text="Here" BeforePrintEvent="MoveLabel"
                Fill.Color="White" EvenStyle="Alternate"/>
            </DataBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>首次导入以变量初值覆盖设计位置。双遍计算和跨页重排始终从原点按绝对序号取值，不改变原对象。</summary>
    /// <returns>严格导入、分页及编辑后重开的任务。</returns>
    [Fact]
    public async Task RecognizedPositionCanBeEditedAndDisabled()
    {
        var report = await ReadAsync(Native);
        var text = Label(report);
        Assert.Equal(42 / 3.78, text.Left, 6);
        Assert.Equal(-6 / 3.78, text.RowStepX, 6);
        var settings = Assert.Single(report.Pages).Settings;
        settings.Height = 34;
        settings.TopMargin = settings.BottomMargin = 5;
        var layout = await PrepareAsync(report);
        Assert.True(layout.Pages.Count > 1);
        var labels = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        Assert.Equal(4, labels.Length);
        for (int index = 0; index < labels.Length; index++)
            Assert.Equal((42 - index * 6) / 3.78, labels[index].Bounds.Left - settings.LeftMargin, 5);
        Assert.Equal("#781924", labels[1].Background);
        Assert.Equal(labels[1].Background, labels[3].Background);
        Assert.NotEqual(labels[0].Background, labels[1].Background);
        Assert.Equal(42 / 3.78, text.Left, 6);
        text.RowStepX = 0;
        text.Left = 11;
        using var stream = new MemoryStream();
        await new FrxReportTemplateSerializer().WriteAsync(report, stream, new());
        var reopened = await ReadAsync(Encoding.UTF8.GetString(stream.ToArray()));
        Assert.Equal(report.ScriptCode, reopened.ScriptCode);
        Assert.Equal(0d, Label(reopened).RowStepX);
        Assert.Equal(11d, Label(reopened).Left, 5);
        Assert.Single(Label(reopened).ConditionalFormats);
    }

    /// <summary>通过设计器编辑原始 FRX 的左边距或步长时，保存差异必须保留另一个从脚本投影来的数值。</summary>
    /// <param name="changeLeft">只编辑左边距时为真，否则只编辑步长。</param>
    /// <returns>按原始 XML 合并差异并重开复查的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SourceEditsKeepBothCoordinates(bool changeLeft)
    {
        var state = new DesignerState();
        await state.OpenTemplateAsync(Native, "initial.frx");
        Assert.Null(state.ErrorMessage);
        var text = Label(state.Report);
        if (changeLeft) text.Left = 10;
        else text.RowStepX = 3;
        state.MarkChanged();
        var saved = await state.SaveTemplateAsync("changed.frx");
        Assert.Null(state.ErrorMessage);
        var copy = new DesignerState();
        await copy.OpenTemplateAsync(saved, "changed.frx");
        Assert.Null(copy.ErrorMessage);
        Assert.Empty(copy.ImportDiagnostics);
        Assert.Equal(text.Left, Label(copy.Report).Left, 4);
        Assert.Equal(text.RowStepX, Label(copy.Report).RowStepX, 6);
        Assert.Equal(state.Report.ScriptCode, copy.Report.ScriptCode);
    }

    /// <summary>未完全匹配的事件不能从任意脚本中截取局部赋值。严格模式必须明确拒绝。</summary>
    /// <param name="before">原始片段。</param>
    /// <param name="after">未知操作、错绑事件或非法声明。</param>
    /// <returns>严格读取失败的任务。</returns>
    [Theory]
    [InlineData("position -= 6;", "position -= 6; Other();")]
    [InlineData("position -= 6;", "x -= 6;")]
    [InlineData("Label.Left", "Another.Left")]
    [InlineData("private void MoveLabel", "private void Unrelated")]
    [InlineData("42;", "2147483648;")]
    [InlineData("CSharp", "VisualBasic")]
    [InlineData("EvenStyle=", "ArtsReport.RowStepX=\"NaN\" EvenStyle=")]
    public async Task RejectsUnrecognizedPositionScript(string before, string after)
    {
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(Native.Replace(before, after)));
    }

    /// <summary>只添加一个带步长的文本，检查撤销、三种格式重开、各行坐标和 PDF 路径；无脚本模板不产生脚本。</summary>
    /// <param name="extension">设计模板格式。</param>
    /// <returns>空白设计及输出检查。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task BlankTextStepIsUndoableAndPrintable(string extension)
    {
        DesignerState state = new();
        state.NewBlankReport();
        var band = state.Report.Pages.Single().Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.RowCount = 3;
        state.SelectBand(band);
        state.AddText();
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        double left = text.Left;
        state.SetTextRowStep(text, double.NaN);
        Assert.Equal(0d, text.RowStepX);
        state.SetTextRowStep(text, 6.25);
        await state.UndoAsync();
        Assert.Equal(0d, Label(state.Report).RowStepX);
        await state.RedoAsync();
        Assert.Equal(6.25, Label(state.Report).RowStepX);
        string name = "stair." + extension;
        string content = await state.SaveTemplateAsync(name);
        Assert.Null(state.ErrorMessage);
        var copy = new DesignerState();
        await copy.OpenTemplateAsync(content, name);
        Assert.Null(copy.ErrorMessage);
        Assert.Empty(copy.ImportDiagnostics);
        Assert.True(string.IsNullOrEmpty(copy.Report.ScriptCode));
        var layout = await PrepareAsync(copy.Report);
        var labels = layout.Pages.SelectMany(page => page.Bands).SelectMany(item => item.Components).ToArray();
        Assert.Equal(3, labels.Length);
        for (int i = 0; i < labels.Length; i++)
            Assert.Equal(copy.Report.Pages.Single().Settings.LeftMargin + left + i * 6.25, labels[i].Bounds.Left, 5);
        Assert.NotEmpty(await copy.PreviewHtmlAsync());
        Assert.StartsWith("data:application/pdf;base64,", await copy.ExportPdfDataUrlAsync());
    }

    /// <summary>查找测试中唯一的数据带普通文本。</summary>
    /// <param name="report">刚加载或撤销后的报表。</param>
    /// <returns>本次校验的实际组件实例。</returns>
    private static TextObject Label(ReportDocument report) =>
        Assert.IsType<TextObject>(Assert.Single(report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)));

    /// <summary>用实际基本表达式执行器求出交替行背景。</summary>
    /// <param name="report">当前设计或导入模板。</param>
    /// <returns>排版后的所有页面。</returns>
    private static Task<ReportLayoutDocument> PrepareAsync(ReportDocument report)
    {
        BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }

    /// <summary>使用严格 FRX 入口，遇到无法表示的混合操作即失败。</summary>
    /// <param name="content">内存中生成的模板。</param>
    /// <returns>完整的声明式模型。</returns>
    private static async Task<ReportDocument> ReadAsync(string content)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}
