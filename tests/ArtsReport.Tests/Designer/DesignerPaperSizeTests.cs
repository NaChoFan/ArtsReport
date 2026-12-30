using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证设计器选纸、方向、模板往返和撤销使用相同的页面实际尺寸。</summary>
public sealed class DesignerPaperSizeTests
{
    /// <summary>一次选纸只影响当前页面的宽高，保留边距与分栏，单步即可撤销或重做。</summary>
    /// <returns>等待历史快照恢复完成的任务。</returns>
    [Fact]
    public async Task PaperChangeIsOneUndoStepAndPreservesOtherSettings()
    {
        DesignerState state = new();
        var page = state.SelectedPage!;
        state.SelectPage(page);
        page.Settings.LeftMargin = 14;
        page.Settings.ColumnCount = 2;
        page.Settings.MirrorMargins = true;
        state.SetPaperSize(page, "A4");
        state.SetPaperSize(page, "Unknown");
        Assert.False(state.CanUndo);

        state.SetPaperSize(page, "A3");
        Assert.True(state.HasUnsavedChanges);
        Assert.Equal((297d, 420d), (page.Settings.Width, page.Settings.Height));
        Assert.Equal(14, page.Settings.LeftMargin);
        Assert.Equal(2, page.Settings.ColumnCount);
        Assert.True(page.Settings.MirrorMargins);
        await state.UndoAsync();
        Assert.False(state.CanUndo);
        Assert.Equal("A4", DesignerState.GetPaperSizeName(state.SelectedPage!.Settings));
        await state.RedoAsync();
        Assert.Equal("A3", DesignerState.GetPaperSizeName(state.SelectedPage!.Settings));
    }

    /// <summary>非标纸切换方向只调整长短边，切页后旧页面的选纸和方向事件均失效。</summary>
    [Fact]
    public void CustomSizesAndStaleEventsDoNotOverwriteAnotherPage()
    {
        DesignerState state = new();
        var page = state.SelectedPage!;
        page.Settings.Width = 80;
        page.Settings.Height = 130.5;
        state.SetPageOrientation(page, PageOrientation.Landscape);
        Assert.Equal((130.5, 80d), (page.Settings.Width, page.Settings.Height));
        Assert.Empty(DesignerState.GetPaperSizeName(page.Settings));
        state.AddPage();
        state.SetPaperSize(page, "A3");
        state.SetPageOrientation(page, PageOrientation.Portrait);
        Assert.Equal((130.5, 80d), (page.Settings.Width, page.Settings.Height));
        Assert.Equal("A4", DesignerState.GetPaperSizeName(state.SelectedPage!.Settings));
        Assert.Equal(PageOrientation.Portrait, state.SelectedPage.Settings.Orientation);
    }

    /// <summary>旧模板的方向标记可能与宽高不一致，识别和纠正方向都不应将横纸转回竖纸。</summary>
    [Fact]
    public void RecognizesSwappedEdgesWithoutRoundingCustomMeasurements()
    {
        DesignerState state = new();
        var page = state.SelectedPage!;
        page.Settings.Width = 297.0001;
        page.Settings.Height = 210;
        Assert.Equal("A4", DesignerState.GetPaperSizeName(page.Settings));
        state.SetPageOrientation(page, PageOrientation.Landscape);
        Assert.Equal((297.0001, 210d), (page.Settings.Width, page.Settings.Height));
        Assert.Equal(PageOrientation.Landscape, page.Settings.Orientation);
        page.Settings.Width = 297.1;
        Assert.Empty(DesignerState.GetPaperSizeName(page.Settings));
    }

    /// <summary>横向选纸后保存并重开模板，使用实际宽高恢复纸型和方向。</summary>
    /// <param name="fileName">决定模板格式的文件名，测试仅在内存中往返。</param>
    /// <returns>模板写入和读取完成的任务。</returns>
    [Theory]
    [InlineData("paper.artsreport.json")]
    [InlineData("paper.xml")]
    [InlineData("paper.frx")]
    public async Task LandscapePaperSurvivesTemplateRoundTrip(string fileName)
    {
        DesignerState state = new();
        var page = state.SelectedPage!;
        state.SetPageOrientation(page, PageOrientation.Landscape);
        state.SetPaperSize(page, "Letter");
        var content = await state.SaveTemplateAsync(fileName);
        Assert.Null(state.ErrorMessage);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(content, fileName);
        Assert.Null(reopened.ErrorMessage);
        var settings = reopened.SelectedPage!.Settings;
        Assert.Equal((279.4, 215.9), (settings.Width, settings.Height));
        Assert.Equal(PageOrientation.Landscape, settings.Orientation);
        Assert.Equal("Letter", DesignerState.GetPaperSizeName(settings));
    }
}
