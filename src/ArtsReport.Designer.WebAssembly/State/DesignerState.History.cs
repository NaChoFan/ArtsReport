using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>管理编辑历史及其选择上下文，保持模板和临时预览数据隔离。</summary>
public sealed partial class DesignerState
{
    /// <summary>切换模板库文档时清空两个编辑栈，避免把上一份模板撤销到当前编码并覆盖保存。</summary>
    internal void ClearTemplateHistory()
    {
        _undoSnapshots.Clear();
        _redoSnapshots.Clear();
        NotifyChanged();
    }

    /// <summary>
    /// 撤销最近一次编辑操作。
    /// </summary>
    /// <returns>异步任务。</returns>
    public async Task UndoAsync()
    {
        if (!CanUndo)
        {
            return;
        }

        DesignerEditSnapshot currentSnapshot = SaveSnapshot();
        DesignerEditSnapshot previousSnapshot = _undoSnapshots[^1];
        _undoSnapshots.RemoveAt(_undoSnapshots.Count - 1);
        _redoSnapshots.Add(currentSnapshot);
        await RestoreSnapshotAsync(previousSnapshot, "已撤销。").ConfigureAwait(false);
    }

    /// <summary>
    /// 重做最近一次撤销的编辑操作。
    /// </summary>
    /// <returns>异步任务。</returns>
    public async Task RedoAsync()
    {
        if (!CanRedo)
        {
            return;
        }

        DesignerEditSnapshot currentSnapshot = SaveSnapshot();
        DesignerEditSnapshot nextSnapshot = _redoSnapshots[^1];
        _redoSnapshots.RemoveAt(_redoSnapshots.Count - 1);
        _undoSnapshots.Add(currentSnapshot);
        await RestoreSnapshotAsync(nextSnapshot, "已重做。").ConfigureAwait(false);
    }

    /// <summary>先捕获当前文档，成功后才清空重做栈。</summary>
    private void CaptureUndoSnapshot()
    {
        _undoSnapshots.Add(SaveSnapshot());
        _redoSnapshots.Clear();
    }

    /// <summary>序列化报表并同时记录设计器选择上下文，供撤销和重做完整恢复用户操作位置。</summary>
    private DesignerEditSnapshot SaveSnapshot()
    {
        // 单元格允许匿名和合并。以本次快照的实际格顺序记录活动格与锚点，不把设计器选区写入模板。
        (int Active, int Anchor, int Child)? range = null;
        if (SelectedComponent is TableObject table && SelectedTableCell is TableCell current)
        {
            var cells = table.Rows.SelectMany(row => row.Cells).ToList();
            range = (cells.IndexOf(current), cells.IndexOf(_selectedTableCellAnchor ?? current),
                SelectedCellObject is { } child ? current.Components.IndexOf(child) : -1);
        }
        return new DesignerEditSnapshot(
            ReportTemplateService.CaptureSnapshot(Report),
            SelectedPage?.Id,
            SelectedBand?.Id,
            _selectedComponents.Select(component => component.Id).ToArray(),
            ImportDiagnostics.ToArray(), _requiresPreviewData, _openedFrx, _frxSource, range);
    }

    /// <summary>恢复报表内容及选择；报表根节点保持无页面选择，仅失效的非空页面标识回退到首个页面。</summary>
    private async Task RestoreSnapshotAsync(DesignerEditSnapshot snapshot, string statusMessage)
    {
        await using MemoryStream stream = new(snapshot.ReportJson, writable: false);
        ReportDocument report = await _templateService.LoadAsync(stream, "report.artsreport.json").ConfigureAwait(false);
        InvalidateValidationIssues(documentChanged: true);
        InvalidateScriptAnalysis();
        // 旧快照可能早于宿主数据授权；撤销本身不能撤掉受控模式、重新允许模板SQL/文件回退。
        ResetPreviewData(_requiresPreviewData || snapshot.RequiresPreviewData, true);
        Report = report;
        _openedFrx = snapshot.OpenedFrx;
        _frxSource = snapshot.FrxSource;
        ImportDiagnostics = snapshot.ImportDiagnostics;
        // null 是显式选择报表根节点，不是失效页面；否则查询参数撤销会把用户送到页面属性。
        SelectedPage = snapshot.SelectedPageId is null ? null
            : Report.Pages.FirstOrDefault(page => string.Equals(page.Id, snapshot.SelectedPageId, StringComparison.Ordinal))
                ?? Report.Pages.FirstOrDefault();
        SelectedBand = SelectedPage?.Bands.FirstOrDefault(band => string.Equals(band.Id, snapshot.SelectedBandId, StringComparison.Ordinal));
        ResetComponentSelection();
        if (SelectedBand is not null && snapshot.SelectedComponentIds.Count > 0)
        {
            // 单选只找一次即可。多选先按文档顺序分组，重复标识仍取首个命中，选择顺序决定主对象。
            IEnumerable<ReportComponent> components = EnumerateComponents(SelectedBand.Components);
            var byId = snapshot.SelectedComponentIds.Count > 1
                ? components.ToLookup(item => item.Id, StringComparer.Ordinal)
                : null;
            foreach (string id in snapshot.SelectedComponentIds)
            {
                ReportComponent? component = byId is null
                    ? components.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal))
                    : byId[id].FirstOrDefault();
                if (component is not null) _selectedComponents.Add(component);
            }
        }
        SelectedComponent = _selectedComponents.LastOrDefault();
        if (SelectedComponent is TableObject table && snapshot.CellRange is { } range)
        {
            // 模板恢复产生了新的对象引用。同步还原两端，防止撤销清空后再次按 Delete 误删整张表。
            var cells = table.Rows.SelectMany(row => row.Cells).ToList();
            _selectedTableCell = cells.ElementAtOrDefault(range.Active);
            _selectedTableCellAnchor = cells.ElementAtOrDefault(range.Anchor) ?? _selectedTableCell;
            _selectedCellObject = _selectedTableCell?.Components.ElementAtOrDefault(range.Child);
        }
        HasUnsavedChanges = !snapshot.ReportJson.AsSpan().SequenceEqual(_savedReportJson);
        ErrorMessage = null;
        StatusMessage = statusMessage;
        NotifyChanged();
    }
}
