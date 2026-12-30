using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>从当前编辑状态建立结构面板的隔离草稿。用户取消窗口时不改变报表、历史或临时数据。</summary>
    internal StructureSheet BeginStructureEdit()
    {
        var snapshot = SaveSnapshot();
        var draft = JsonSerializer.Deserialize(snapshot.ReportJson, ReportJsonSerializerContext.Default.ReportDocument)
            ?? throw new InvalidOperationException("当前结构无法编辑。");
        return new StructureSheet(snapshot, draft);
    }

    /// <summary>将界面中的多项编辑合成一次可撤销操作。保留原始 FRX 会话，修改后的数据字典需要重新载入业务数据。</summary>
    internal async Task ApplyStructureEditAsync(StructureSheet sheet)
    {
        if (IsBusy || !SaveSnapshot().ReportJson.AsSpan().SequenceEqual(sheet.Start.ReportJson))
            throw new InvalidOperationException("当前报表已经变化，请关闭面板后重新编辑。");
        var values = ReportTemplateService.CaptureSnapshot(sheet.Document);
        if (values.AsSpan().SequenceEqual(sheet.Start.ReportJson)) return;
        if (sheet.Document.Pages.Count == 0) throw new InvalidOperationException("请保留至少一个报表页。");
        var current = SaveSnapshot();
        var next = current with { ReportJson = values };
        await RestoreSnapshotAsync(next, "已应用结构调整。若修改了数据字典，请重新提供预览数据。");
        _undoSnapshots.Add(current);
        _redoSnapshots.Clear();
        NotifyChanged();
    }
}
