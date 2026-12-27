using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components.Canvas;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>控制指针预览期间的局部绘制范围和吸附缓存。</summary>
public partial class ReportCanvas
{
    // 每批共用一个渲染边界，减少大型报表的组件实例数，同时限制单次移动需要重建的节点数。
    private const int ComponentBatchSize = 12;
    private bool _renderingPointerFrame;
    private HashSet<(ReportBand Band, int Start)>? _movingBatches;
    private PointerSnapTargets? _snapTargets;
    private IReadOnlyList<ReportComponent>? _pointerSelectionPath;

    /// <summary>只在同步构建本次指针帧时允许跳过静止组件，常规重绘始终读取完整状态。</summary>
    /// <returns>在画布调度器上请求更新的任务。</returns>
    private Task RenderPointerFrameAsync() => InvokeAsync(() =>
    {
        _renderingPointerFrame = true;
        try
        {
            StateHasChanged();
        }
        finally
        {
            _renderingPointerFrame = false;
        }
    });

    /// <summary>指针开始、结束、撤销或工作区变更时丢弃旧页面的坐标与分批索引。</summary>
    private void ResetPointerCaches()
    {
        _movingBatches = null;
        _snapTargets = null;
        _pointerSelectionPath = null;
    }

    /// <summary>撤销、切页或删除选择后立即解绑旧目标，避免补交坐标写回已替换的对象。</summary>
    private void CancelDetachedPointer()
    {
        if (_capturedPointerId is not long pointerId) return;
        ReportBand? owner = _pointerOperation?.Band ?? _bandResizeOperation?.Band
            ?? _marqueeOperation?.Band ?? _paletteDrawOperation?.Band;
        if ((owner is null || State.SelectedPage?.Bands.Contains(owner) == true)
            && (_pointerOperation is null || State.SelectedComponents.Contains(_pointerOperation.Component))
            && (_tableColumnResizeOperation is null || State.SelectedPage?.Bands.Any(
                band => band.Components.Contains(_tableColumnResizeOperation.Table)) == true)) return;

        _capturedPointerId = null;
        ClearPointerPreview();
        _ = JS.InvokeVoidAsync("artsReportDesigner.stopPointerTracking", _canvasHost, pointerId);
    }

    /// <summary>普通重绘始终重新读取层级，仅在同一轮指针帧内缓存面包屑。</summary>
    /// <returns>从最外层容器到当前所选组件的路径。</returns>
    private IReadOnlyList<ReportComponent> GetSelectedContainerPath()
    {
        if (State.SelectedComponent is null) return [];
        if (!_renderingPointerFrame) return State.GetComponentHierarchy(State.SelectedComponent);
        return _pointerSelectionPath ??= State.GetComponentHierarchy(State.SelectedComponent);
    }

    /// <summary>判断一批组件在当前帧能否复用原渲染树。框选、报表带和参考线只改外层。</summary>
    /// <param name="band">报表带。</param>
    /// <param name="start">批内第一个组件的索引。</param>
    /// <returns>本帧不需要重建该批组件时为真。</returns>
    private bool ShouldFreezeBatch(ReportBand band, int start)
    {
        if (_selectionBatches is { } selection)
        {
            int index = start / ComponentBatchSize;
            return selection.Band != band || (index != selection.Before && index != selection.After);
        }
        if (!_renderingPointerFrame) return false;
        _movingBatches ??= FindMovingBatches();
        return !_movingBatches.Contains((band, start));
    }

    /// <summary>按当前选择一次性定位移动、缩放或调整列宽需要重绘的批次。</summary>
    /// <returns>包含活动组件或其父容器的批次。</returns>
    private HashSet<(ReportBand, int)> FindMovingBatches()
    {
        HashSet<(ReportBand, int)> batches = [];
        if (State.SelectedPage is null || (_pointerOperation is null && _tableColumnResizeOperation is null))
            return batches;
        HashSet<ReportComponent> selected = State.SelectedComponents.ToHashSet();
        if (_pointerOperation?.OwnerContainer is not null && GetSelectedContainerPath().FirstOrDefault() is { } root)
            selected.Add(root);
        foreach (ReportBand band in State.SelectedPage.Bands)
        {
            for (int index = 0; index < band.Components.Count; index++)
            {
                ReportComponent component = band.Components[index];
                if (selected.Contains(component) || component == _tableColumnResizeOperation?.Table)
                    batches.Add((band, index / ComponentBatchSize * ComponentBatchSize));
            }
        }
        return batches;
    }
}
