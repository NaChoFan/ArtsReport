using System.Text;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>管理成功写入文件的内容保存点，不把生成文本或开始下载当作保存成功。</summary>
public sealed partial class DesignerState
{
    private byte[]? _savedReportJson;
    private string? _lastFileStatus;

    /// <summary>将文件操作结果交给画布的状态栏，保留当前文档及错误详情。</summary>
    /// <param name="message">文件命令的结果提示。</param>
    internal void ReportFileStatus(string message)
    {
        StatusMessage = _lastFileStatus = message;
        Changed?.Invoke();
    }

    /// <summary>恢复 JSON 草稿但不建立文件保存点；解析失败保持当前模型不变。</summary>
    /// <param name="json">显式选择恢复的完整模型 JSON。</param>
    public async Task RestoreRecoveryDraftAsync(string json)
    {
        await OpenTemplateAsync(json, "recovery.artsreport.json").ConfigureAwait(false);
        if (ErrorMessage is not null) return;
        _savedReportJson = null;
        HasUnsavedChanges = true;
        StatusMessage = "已恢复草稿，请另存为正式模板文件。";
        NotifyChanged();
    }

    /// <summary>获取与选择状态无关的完整模型快照，供宿主在写入成功后确认保存点。</summary>
    public Task<string> CaptureSavePointAsync() =>
        Task.FromResult(Encoding.UTF8.GetString(ReportTemplateService.CaptureSnapshot(Report)));

    /// <summary>文件写入成功后登记快照；写入期间发生的新修改不得被误标为已保存。</summary>
    /// <param name="snapshot">写入前捕获的完整模型 JSON，而不是可能有损的兼容格式文本。</param>
    /// <returns>当前模型是否仍与已写入快照完全一致。</returns>
    public Task<bool> ConfirmFileSavedAsync(string snapshot) => ConfirmSavedAsync(snapshot, "文件已保存");

    /// <summary>宿主接受模型后登记保存点，不把内存回写描述为文件已落盘。</summary>
    /// <param name="snapshot">宿主接受前捕获的完整模型快照。</param>
    /// <returns>当前模型是否仍与宿主接受的快照一致。</returns>
    public Task<bool> ConfirmHostSavedAsync(string snapshot) => ConfirmSavedAsync(snapshot, "当前报表已接收修改");

    /// <summary>本地打开或文本导入不代表宿主已接收，保留未提交标记；不修改模型内容或执行脚本。</summary>
    public void MarkHostDraftUnsaved()
    {
        _savedReportJson = null;
        HasUnsavedChanges = true;
        StatusMessage = "模板已打开，尚未保存到当前报表。";
        NotifyChanged();
    }

    /// <summary>以写入前的内容登记保存点，保留写入期间产生的后续修改。</summary>
    /// <param name="snapshot">写入前由设计器捕获的模板 JSON。</param>
    /// <param name="message">宿主或文件写入的结果。</param>
    /// <returns>当前模型是否与写入内容一致。</returns>
    private Task<bool> ConfirmSavedAsync(string snapshot, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(snapshot);
        _savedReportJson = Encoding.UTF8.GetBytes(snapshot);
        HasUnsavedChanges = !ReportTemplateService.CaptureSnapshot(Report).AsSpan().SequenceEqual(_savedReportJson);
        StatusMessage = HasUnsavedChanges ? message + "，但当前报表仍有后续修改。" : message + "。";
        NotifyChanged();
        return Task.FromResult(!HasUnsavedChanges);
    }
}
