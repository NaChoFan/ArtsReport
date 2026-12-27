using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Export.Common;
using ArtsReport.Layout;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>从空白页新建文本，验证模板内容往返和窄框自动缩小，不依赖外部数据源。</summary>
public sealed class TextBoxDesignTests
{
    /// <summary>用画布和功能区命令编辑文本，并按属性面板的撤销方式提交其余设置。</summary>
    /// <param name="fileName">供设计器选择序列化器的文件名。</param>
    /// <returns>完成撤销、重做及另一个设计会话重开的任务。</returns>
    [Theory]
    [InlineData("blank.frx")]
    [InlineData("blank.artsreport.json")]
    [InlineData("blank.artsreport.xml")]
    public async Task BlankDesignerPreservesMultilineTextAndLayout(string fileName)
    {
        DesignerState state = new();
        state.NewReport();
        state.AddText();
        TextObject text = Assert.IsType<TextObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(text, "首行\n\n末行");
        state.SetSelectedTextHorizontalAlignment(TextHorizontalAlignment.Right);
        state.SetSelectedTextVerticalAlignment(TextVerticalAlignment.Center);
        state.CaptureEditSnapshot();
        text.WordWrap = false;
        text.Trimming = TextTrimming.EllipsisWord;
        text.AutoShrink = TextAutoShrinkMode.FontSize;
        text.AutoShrinkMinSize = 6.5;
        text.Padding = new() { Left = 1.25, Top = .5, Right = .75, Bottom = 1 };
        state.MarkChanged();

        await state.UndoAsync();
        var previous = Assert.IsType<TextObject>(Assert.Single(state.Report.Pages[0].Bands[0].Components));
        Assert.True(previous.WordWrap);
        Assert.Null(previous.Padding);
        await state.RedoAsync();
        string saved = await state.SaveTemplateAsync(fileName);
        Assert.Null(state.ErrorMessage);
        Assert.True(state.HasUnsavedChanges);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(saved, fileName);
        Assert.Null(reopened.ErrorMessage);
        var result = Assert.IsType<TextObject>(Assert.Single(reopened.Report.Pages[0].Bands.SelectMany(b => b.Components)));
        Assert.Equal(new[] { "首行", "", "末行" }, MeasuredTextLineBreaker.SplitLines(DesignerState.GetInlineEditText(result)));
        Assert.False(result.WordWrap);
        Assert.Equal(TextTrimming.EllipsisWord, result.Trimming);
        Assert.Equal(TextAutoShrinkMode.FontSize, result.AutoShrink);
        Assert.Equal(6.5, result.AutoShrinkMinSize);
        Assert.Equal(TextHorizontalAlignment.Right, result.HorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Center, result.VerticalAlignment);
        reopened.Viewport.SetZoom(125);
        string css = DesignerComponentVisualBuilder.BuildTextStyle(result, reopened.Viewport);
        Assert.Contains("inset:2px 3px 4px 5px", css, StringComparison.Ordinal);
        Assert.Contains("white-space:pre;", css, StringComparison.Ordinal);
        Assert.Contains("align-items:center", css, StringComparison.Ordinal);
    }

    /// <summary>手动换行分别测量。缩小字号应适应留白后的单行宽度，最小值不应放大原字。</summary>
    /// <param name="legacy">是否同时验证旧桌面宿主的行距准备。</param>
    /// <returns>比较模板原值、最终字号与实际整形宽度的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShrinkMeasuresEachLineAndNeverEnlarges(bool legacy)
    {
        var report = ReportDocumentFactory.CreateBlank();
        var band = report.Pages[0].Bands[0];
        band.Height = 50;
        var source = new TextObject
        {
            Name = "Caption", Text = "12345\n12345", WordWrap = false, Width = 20, Height = 15,
            FontFamily = "Arial", FontSize = 10, AutoShrink = TextAutoShrinkMode.FontSize, AutoShrinkMinSize = 4,
            Padding = new() { Left = 2, Right = 2 },
        };
        band.Components.Add(source);
        var engine = new ReportLayoutEngine();
        var measurer = new SkiaReportTextMeasurer();
        var options = new ReportLayoutOptions { TextMeasurer = measurer, UseLegacyTextLayout = legacy };
        var normal = (await engine.LayoutAsync(report, options)).Pages[0].Bands[0].Components[0];
        Assert.Equal(10, normal.FontSize);
        // 根据当前机器的数字宽度构造窄列，避免依赖具体安装字体。
        double available = measurer.MeasureWidth("12345", normal) * .75;
        source.Width = available + 4;
        var reduced = (await engine.LayoutAsync(report, options)).Pages[0].Bands[0].Components[0];
        Assert.InRange(reduced.FontSize!.Value, 4.01, 9.99);
        Assert.True(measurer.MeasureWidth("12345", reduced) <= available + .000001);
        Assert.Equal(10, source.FontSize);
        source.Width = 4.1;
        var minimum = (await engine.LayoutAsync(report, options)).Pages[0].Bands[0].Components[0];
        Assert.Equal(4, minimum.FontSize);
        source.AutoShrinkMinSize = 15;
        var unchanged = (await engine.LayoutAsync(report, options)).Pages[0].Bands[0].Components[0];
        Assert.Equal(10, unchanged.FontSize);
    }
}
