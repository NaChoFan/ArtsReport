using Microsoft.AspNetCore.Components;

namespace ArtsReport.Designer.WebAssembly.Components.Canvas;

/// <summary>执行已通过状态通知或局部预览更新画布的事件，避免 Blazor 在事件开始和异步返回时重复重绘。</summary>
internal sealed class CanvasEventReceiver : IHandleEvent
{
    /// <summary>无状态接收器可以共用，回调委托仍由各自的画布持有。</summary>
    internal static readonly CanvasEventReceiver Instance = new();

    /// <inheritdoc />
    Task IHandleEvent.HandleEventAsync(EventCallbackWorkItem callback, object? arg) => callback.InvokeAsync(arg);
}
