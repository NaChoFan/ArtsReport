using Microsoft.JSInterop;

namespace ArtsReport.Tests.Fixtures;

/// <summary>仅供静态渲染已注入浏览器服务的设计器组件，不运行真实脚本。</summary>
internal sealed class NoOpJavaScript : IJSRuntime
{
    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
}
