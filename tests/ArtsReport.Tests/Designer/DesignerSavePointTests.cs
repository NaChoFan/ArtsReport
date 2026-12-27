using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证文件保存点与撤销重做、异步写入期间编辑的关系。</summary>
public sealed class DesignerSavePointTests
{
    /// <summary>历史和保存点共用紧凑格式，实际模板文件保留缩进，多选顺序及主对象在撤销后不变。</summary>
    [Fact]
    public async Task UndoRestoresMultiSelectionInUserOrderAndKeepsFileFormatting()
    {
        DesignerState state = new();
        state.AddText();
        var first = state.SelectedComponent!;
        state.AddText();
        var second = state.SelectedComponent!;
        state.SelectComponent(first, true);
        string snapshot = await state.CaptureSavePointAsync();
        Assert.DoesNotContain("\n", snapshot);
        Assert.Contains("\n", await state.SaveJsonAsync());
        Assert.True(await state.ConfirmFileSavedAsync(snapshot));
        state.NudgeSelectedComponents(1, 0);
        await state.UndoAsync();
        Assert.Equal(new[] { second.Id, first.Id }, state.SelectedComponents.Select(component => component.Id));
        Assert.Equal(first.Id, state.SelectedComponent?.Id);
        Assert.False(state.HasUnsavedChanges);
        await state.RedoAsync();
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>宿主接受模型和磁盘落盘是不同事实，保存点可以共用但提示不得混淆。</summary>
    [Fact]
    public async Task HostAcceptanceUsesSavePointWithoutClaimingFileWrite()
    {
        DesignerState state = new(); state.AddText();
        string snapshot = await state.CaptureSavePointAsync();
        Assert.True(await state.ConfirmHostSavedAsync(snapshot));
        Assert.False(state.HasUnsavedChanges);
        Assert.DoesNotContain("文件已保存", state.StatusMessage);
        state.AddText();
        Assert.False(await state.ConfirmHostSavedAsync(snapshot));
        Assert.True(state.HasUnsavedChanges);
        await state.UndoAsync(); Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>从本地打开的模板虽是完整文件，也不代表已提交到宿主Report。</summary>
    [Fact]
    public async Task LocalOpenForHostRetainsSubmissionWarning()
    {
        DesignerState state = new();
        string json = await state.CaptureSavePointAsync();
        await state.OpenTemplateAsync(json, "local.artsreport.json");
        Assert.False(state.HasUnsavedChanges);
        var document = state.Report;
        state.MarkHostDraftUnsaved();
        Assert.Same(document, state.Report); Assert.True(state.HasUnsavedChanges);
        Assert.True(await state.ConfirmHostSavedAsync(await state.CaptureSavePointAsync()));
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>恢复草稿不能冒充正式文件保存，且无需按建议文件名解析 FRX。</summary>
    [Fact]
    public async Task RecoveryRemainsDirtyAndCanUndo()
    {
        DesignerState source = new();
        source.AddText();
        string json = await source.CaptureSavePointAsync();
        DesignerState state = new();
        await state.RestoreRecoveryDraftAsync(json);
        Assert.Null(state.ErrorMessage);
        Assert.True(state.HasUnsavedChanges);
        Assert.Equal(1, state.Report.Pages[0].Bands.Sum(band => band.Components.Count));
        await state.UndoAsync();
        Assert.Equal(0, state.Report.Pages[0].Bands.Sum(band => band.Components.Count));
    }

    /// <summary>损坏草稿保留当前设计现场与选中对象。</summary>
    [Fact]
    public async Task InvalidRecoveryPreservesDocument()
    {
        DesignerState state = new();
        state.AddText();
        var original = state.Report;
        var selected = state.SelectedComponent;
        await state.RestoreRecoveryDraftAsync("invalid");
        Assert.NotNull(state.ErrorMessage);
        Assert.Same(original, state.Report);
        Assert.Same(selected, state.SelectedComponent);
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>成功写入才清除脏状态，撤销回到保存点后恢复干净状态。</summary>
    [Fact]
    public async Task SavedSnapshotTracksUndoAndRedo()
    {
        DesignerState state = new();
        state.AddText();
        string point = await state.CaptureSavePointAsync();
        Assert.True(state.HasUnsavedChanges);
        Assert.True(await state.ConfirmFileSavedAsync(point));
        state.AddText();
        Assert.True(state.HasUnsavedChanges);
        await state.UndoAsync();
        Assert.False(state.HasUnsavedChanges);
        await state.RedoAsync();
        Assert.True(state.HasUnsavedChanges);
    }

    /// <summary>旧快照完成写入不能清除写入期间新产生的修改。</summary>
    [Fact]
    public async Task LateSaveDoesNotHideNewEdits()
    {
        DesignerState state = new();
        state.AddText();
        string point = await state.CaptureSavePointAsync();
        state.AddText();
        Assert.False(await state.ConfirmFileSavedAsync(point));
        Assert.True(state.HasUnsavedChanges);
        await state.UndoAsync();
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>重新打开的文档也应拥有保存点，编辑后撤销能恢复干净状态。</summary>
    [Fact]
    public async Task OpenEstablishesSavePoint()
    {
        DesignerState state = new();
        string json = await state.SaveJsonAsync();
        await state.OpenJsonAsync(json);
        state.AddText();
        await state.UndoAsync();
        Assert.False(state.HasUnsavedChanges);
    }
}
