using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components.Canvas;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>分离需要重绘的操作和只传递输入的事件，合并一次按下过程中的选区刷新。</summary>
public partial class ReportCanvas
{
    private EventCallback<KeyboardEventArgs> _keyDown;
    private EventCallback<KeyboardEventArgs> _keyUp;
    private EventCallback<PointerEventArgs> _pointerEnd;
    private bool _collectingSelection;
    private (ReportBand Band, int Before, int After)? _selectionBatches;

    /// <summary>每个画布只创建一次常用委托。键盘操作通过状态变更和显式的原位编辑刷新界面。</summary>
    private void BindInputEvents()
    {
        _keyDown = new(CanvasEventReceiver.Instance, (Func<KeyboardEventArgs, Task>)HandleCanvasKeyDown);
        _keyUp = new(CanvasEventReceiver.Instance, (Action<KeyboardEventArgs>)HandleCanvasKeyUp);
        _pointerEnd = new(CanvasEventReceiver.Instance, (Func<PointerEventArgs, Task>)EndCanvasPointer);
    }

    /// <summary>为一次组件按下创建绑定到命中对象的事件，直接沿用拖放和绘制的处理逻辑。</summary>
    /// <param name="component">指针命中的顶层组件。</param>
    /// <param name="band">组件所属报表带。</param>
    /// <returns>由画布主动控制刷新时机的指针回调。</returns>
    private EventCallback<PointerEventArgs> ComponentPointerDown(ReportComponent component, ReportBand band) =>
        new(CanvasEventReceiver.Instance, (Func<PointerEventArgs, Task>)(args => StartComponentPointerAsync(component, band, args)));

    /// <summary>选区和指针操作均在首次等待浏览器前建立，一次绘制即可同时展示这两项状态。</summary>
    /// <param name="component">命中的组件。</param>
    /// <param name="band">组件所属报表带。</param>
    /// <param name="args">原始指针事件。</param>
    /// <returns>焦点及指针捕获完成的任务。</returns>
    private Task StartComponentPointerAsync(ReportComponent component, ReportBand band, PointerEventArgs args)
    {
        if (args.Button != 0) return Task.CompletedTask;

        var previous = args.AltKey || args.CtrlKey || args.ShiftKey ? null : SingleSelection();
        _collectingSelection = true;
        try
        {
            return HandleComponentPointerDownAsync(component, band, args);
        }
        finally
        {
            // 仅合并同步通知，不能吞掉等待 JS 时其他命令引起的重新绘制。
            _collectingSelection = false;
            RenderSelection(previous);
        }
    }

    /// <summary>方向键仅改变选区，无候选对象时不安排重绘。</summary>
    /// <param name="direction">画布上的导航方向。</param>
    private void Navigate(ComponentNavigationDirection direction)
    {
        var previous = SingleSelection();
        if (previous is null)
        {
            State.SelectComponentInDirection(direction);
            return;
        }

        _collectingSelection = true;
        try { State.SelectComponentInDirection(direction); }
        finally { _collectingSelection = false; }
        if (State.SelectedComponent != previous) RenderSelection(previous);
    }

    /// <summary>仅在普通单选时复用静止组件。原位编辑、拖绘和多选保留完整刷新。</summary>
    /// <returns>可按单选路径处理的组件，复杂操作返回空。</returns>
    private ReportComponent? SingleSelection() =>
        State.SelectedComponents.Count == 1 && State.SelectedTableCell is null &&
        _inlineEditComponent is null && _inlineEditCell is null && _inlineEditMatrix is null &&
        !State.HasPendingPaletteItem && !_capturedPointerId.HasValue ? State.SelectedComponent : null;

    /// <summary>同带顶层单选只重绘旧选区与新选区，跨带或容器内的选择交给完整渲染。</summary>
    /// <param name="previous">选区切换前的单选对象。</param>
    private void RenderSelection(ReportComponent? previous)
    {
        if (previous is not null && State.SelectedBand is { } band &&
            State.SelectedComponents.Count == 1 && State.SelectedComponent is { } current)
        {
            int before = band.Components.IndexOf(previous);
            int after = band.Components.IndexOf(current);
            if (before >= 0 && after >= 0)
                _selectionBatches = (band, before / ComponentBatchSize, after / ComponentBatchSize);
        }
        try { StateHasChanged(); }
        finally { _selectionBatches = null; }
    }
}
