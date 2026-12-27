using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>从空白模板创建普通文字，覆盖功能区、命名样式、局部覆盖、撤销和预览。</summary>
public sealed class DesignerTextFontTests
{
    /// <summary>从首个文本提取字形，再给另一个文本套用样式并显式关闭继承的装饰。</summary>
    /// <param name="fileName">设计器据以选择序列化器的合成文件名。</param>
    /// <returns>完成内存模板往返和预览核对的任务。</returns>
    [Theory]
    [InlineData("font.frx")]
    [InlineData("font.xml")]
    [InlineData("font.json")]
    public async Task NamedFontAndLocalOverrideSurviveDesignerRoundTrip(string fileName)
    {
        DesignerState state = new();
        state.NewReport();
        state.Report.DataSources.Clear();
        state.Report.Pages[0].Bands[1].DataSourceName = null;
        state.AddText();
        state.SetSelectedFontFamily("宋体");
        state.SetSelectedFontSize(10.5);
        state.ToggleSelectedBold();
        state.ToggleSelectedItalic();
        state.ToggleSelectedUnderline();
        state.CreateReportStyleFromSelection();
        var style = Assert.Single(state.Report.Styles);
        Assert.True(style.Underline);
        Assert.Contains("text-decoration:underline", DesignerComponentVisualBuilder.BuildReportStylePreview(style));

        state.AddText();
        state.ApplyReportStyle(style);
        Assert.Contains("宋体", state.InheritedFontLabel);
        Assert.Equal("10.5", state.InheritedFontSizeLabel);
        Assert.True(state.SelectedBold && state.SelectedItalic && state.SelectedUnderline);
        state.ToggleSelectedBold();
        state.ToggleSelectedItalic();
        state.ToggleSelectedUnderline();
        Assert.False(state.SelectedUnderline);
        var template = await state.SaveTemplateAsync(fileName);
        Assert.NotEmpty(template);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(template, fileName);
        Assert.Null(reopened.ErrorMessage);
        var texts = reopened.Report.Pages.SelectMany(page => page.Bands)
            .SelectMany(band => band.Components).OfType<TextObject>().ToArray();
        Assert.Equal(2, texts.Length);
        var named = Assert.Single(reopened.Report.Styles);
        Assert.True(texts[0].ResolveUnderline(named));
        Assert.False(texts[1].ResolveUnderline(named));
        Assert.False(texts[1].Bold);
        Assert.False(texts[1].Italic);
        string editing = DesignerComponentVisualBuilder.BuildInlineTextFont(texts[0], [named], 1.5);
        Assert.Contains("font-family:'宋体'", editing);
        Assert.Contains("font-size:15.75pt", editing);
        Assert.Contains("font-weight:700", editing);
        Assert.Contains("font-style:italic", editing);
        Assert.Contains("text-decoration:underline", editing);
        Assert.DoesNotContain("underline", DesignerComponentVisualBuilder.BuildTextStyle(texts[1], reopened.Viewport, [named]));
        string html = await reopened.PreviewHtmlAsync();
        Assert.Contains("font-size:10.5pt", html);
        Assert.Contains("font-weight:bold", html);
        Assert.Contains("font-style:italic", html);
        Assert.Equal(2, html.Split("text-decoration:underline", StringSplitOptions.None).Length);
    }

    /// <summary>多选下划线只修改普通文字，单次撤销和重做可还原全部目标。</summary>
    /// <returns>验证撤销快照及无效选区操作的任务。</returns>
    [Fact]
    public async Task UnderliningMixedSelectionOnlyChangesOrdinaryText()
    {
        DesignerState state = new();
        state.AddText();
        state.AddText();
        state.AddCellularText();
        state.AddZipCode();
        Assert.False(state.CanUnderlineSelection);
        state.SelectAllComponentsInSelectedBand();
        state.ToggleSelectedUnderline();
        Assert.All(state.SelectedComponents.OfType<TextObject>(), text => Assert.Equal(text.GetType() == typeof(TextObject), text.Underline));
        await state.UndoAsync();
        Assert.All(state.SelectedComponents.OfType<TextObject>(), text => Assert.False(text.Underline));
        await state.RedoAsync();
        Assert.Equal(2, state.SelectedComponents.OfType<TextObject>().Count(text => text.Underline));
        state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        Assert.False(state.CanUnderlineSelection);
        string before = await state.SaveJsonAsync();
        state.ToggleSelectedUnderline();
        Assert.Equal(before, await state.SaveJsonAsync());
    }

    /// <summary>字体名称中的关键词不启用字形，原生混合标志按完整名称解析。</summary>
    /// <returns>读取无脚本合成模板并检查内联标志的任务。</returns>
    [Fact]
    public async Task FamilyNameIsNotAStyleList()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync("""
            <Report><ReportPage><ReportTitleBand Height="60">
              <TextObject Name="First" Font="Bold Italic Underline Family, 10pt" Text="A"/>
              <TextObject Name="Second" Font="Arial, 10pt, style=Bold|Italic, Underline" Text="B"/>
            </ReportTitleBand></ReportPage></Report>
            """, "flags.frx");
        var components = state.Report.Pages.Single().Bands.Single().Components;
        var first = Assert.IsType<TextObject>(components[0]);
        var second = Assert.IsType<TextObject>(components[1]);
        Assert.False(first.Bold);
        Assert.False(first.Italic);
        Assert.False(first.Underline);
        Assert.True(second.Bold);
        Assert.True(second.Italic);
        Assert.True(second.Underline);
    }
}
