using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>检查编辑期间的分析缓存与选区通知，避免依赖机器负载或计时阈值。</summary>
public sealed class DesignerInteractionCostTests
{
    /// <summary>几何编辑仍应标记未保存并使预览失效，脚本分析只在影响其内容的操作后重建。</summary>
    /// <returns>等待生成预览和记录保存点的任务。</returns>
    [Fact]
    public async Task GeometryChangesReuseScriptAnalysisAndInvalidatePreview()
    {
        DesignerState state = new();
        state.AddText();
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        var band = Assert.IsType<ReportBand>(state.SelectedBand);
        state.UpdateReportScriptCode("class ReportScript { void OnPrint() {} }");
        var analysis = state.GetScriptAnalysis();
        Assert.Single(analysis.Methods);
        await state.PreviewHtmlAsync();
        Assert.NotNull(state.PreviewHtml);
        Assert.True(await state.ConfirmFileSavedAsync(await state.CaptureSavePointAsync()));
        state.PreviewMoveSelectedComponents(text, 20, 5);
        Assert.True(state.HasUnsavedChanges);
        Assert.Null(state.PreviewHtml);
        state.PreviewComponentResize(text, text.Left, text.Top, text.Width, text.Height, 10, 0, ComponentResizeHandle.Right);
        state.PreviewBandHeight(band, band.Height + 10);
        state.NudgeSelectedComponents(1, 0);
        Assert.Same(analysis, state.GetScriptAnalysis());

        state.UpdateComponentName(text, "RenamedText");
        Assert.NotSame(analysis, state.GetScriptAnalysis());
        state.UpdateReportScriptCode("");
        var previous = state.GetScriptAnalysis();
        state.NewReport();
        Assert.NotSame(previous, state.GetScriptAnalysis());
    }

    /// <summary>单击和扩选均只发布一次完整的格选区，不先发出清空选择的中间状态。</summary>
    [Fact]
    public void TableSelectionPublishesOnlyFinalState()
    {
        DesignerState state = new();
        state.AddTable();
        var table = Assert.IsType<TableObject>(state.SelectedComponent);
        List<int> counts = [];
        state.Changed += () => counts.Add(state.SelectedTableCells.Count);
        state.SelectTableCell(table, table.Rows[0].Cells[0]);
        state.SelectTableCell(table, table.Rows[1].Cells[1], extendRange: true);
        state.SelectComponent(table);
        Assert.Equal(new[] { 1, 4, 0 }, counts);
    }
}
