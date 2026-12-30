using ArtsReport.Designer.Abstractions;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Designer.WebAssembly.Components;

public partial class DesignerShell
{
    private ElementReference _validationPanel;
    private bool _revealValidationSelection;

    /// <summary>复用现有选择命令定位画布；没有画布对象的连接、关系等问题直接打开对应报表设置。</summary>
    /// <param name="issue">用户点击的校验记录。已替换的检查结果不应改变当前选区。</param>
    /// <returns>需要时等待属性面板展开或设置窗口打开的任务。</returns>
    private async Task LocateValidationIssueAsync(ReportValidationIssue issue)
    {
        if (State.IsBusy || !State.ValidationIssues.Any(current => ReferenceEquals(current, issue))) return;
        ClosePreview();
        if (string.IsNullOrWhiteSpace(issue.ObjectId))
        {
            if (_reportSettingsDialog is not null) await _reportSettingsDialog.OpenForIssueAsync(issue);
            return;
        }

        if (State.IsScriptEditorOpen) State.CloseScriptEditor();
        State.SelectValidationIssue(issue);
        if ((State.SelectedComponent?.Id ?? State.SelectedBand?.Id ?? State.SelectedPage?.Id) != issue.ObjectId) return;
        // 跨页后的画布须等待此次渲染提交，才能滚动到正确的组件或单元格。
        _revealValidationSelection = true;
        if (_layout.InspectorCollapsed) await SetInspectorCollapsedAsync(false);
    }
}
