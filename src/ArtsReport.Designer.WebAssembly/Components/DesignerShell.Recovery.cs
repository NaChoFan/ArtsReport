using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>提供显式会话草稿与刷新保护；不默认持久化包含业务信息的模板。</summary>
public partial class DesignerShell
{
    private async Task SaveRecoveryDraftAsync()
    {
        if (_fileOperationBusy || State.IsBusy) return;
        try
        {
            string json = await State.CaptureSavePointAsync();
            await JavaScript.InvokeVoidAsync("artsReportFiles.saveDraft", json, _templateFileName);
            State.ReportFileStatus("已保存当前页签恢复草稿；这不是正式文件，关闭页签后可能无法恢复。");
        }
        catch (JSException exception) { State.ReportFileStatus($"草稿保存失败：{exception.Message}。请保存模板文件。"); }
    }

    private async Task RestoreRecoveryDraftAsync()
    {
        if (_fileOperationBusy || State.IsBusy) return;
        try
        {
            RecoveryDraft? draft = await JavaScript.InvokeAsync<RecoveryDraft?>("artsReportFiles.loadDraft");
            if (draft is null) { State.ReportFileStatus("当前页签没有恢复草稿。"); return; }
            if (!await ConfirmReplaceAsync()) return;
            _fileOperationBusy = true;
            await State.RestoreRecoveryDraftAsync(draft.Content);
            if (State.ErrorMessage is not null) { State.ReportFileStatus(State.ErrorMessage); return; }
            await ResetSaveTargetAsync();
            _showPreviewPanel = false;
            _templateFileName = IsTemplateFileName(draft.FileName) ? draft.FileName : "recovered.artsreport.json";
            State.ReportFileStatus("已恢复草稿，请保存为正式模板文件。");
        }
        catch (JSException exception) { State.ReportFileStatus($"草稿恢复失败：{exception.Message}"); }
        finally { _fileOperationBusy = false; }
    }

    private async Task ClearRecoveryDraftAsync()
    {
        if (!await JavaScript.InvokeAsync<bool>("confirm", "确定清除当前页签的恢复草稿吗？此操作不改变画布内容。")) return;
        try
        {
            await JavaScript.InvokeVoidAsync("artsReportFiles.clearDraft");
            State.ReportFileStatus("已清除当前页签恢复草稿，画布内容未改变。");
        }
        catch (JSException exception) { State.ReportFileStatus($"清除草稿失败：{exception.Message}"); }
    }

    /// <summary>浏览器会话恢复载荷；内容始终为统一 JSON，不依据显示文件名解释格式。</summary>
    public sealed class RecoveryDraft
    {
        /// <summary>完整模型 JSON 内容。</summary>
        public string Content { get; set; } = string.Empty;
        /// <summary>恢复后建议使用的文件名。</summary>
        public string FileName { get; set; } = string.Empty;
    }
}
