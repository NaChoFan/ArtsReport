using System.Reflection;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>取消/重开/关闭不仅拒绝迟到结果，也结束自有托管等待，不依赖桥接最终自行返回。</summary>
public sealed class ExpressionInteractionLifetimeTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Set(object target, string name, object? value) => typeof(ExpressionEditor).GetProperty(name, Flags)!.SetValue(target, value);
    private static object? Call(object target, string name, params object[] args) => typeof(ExpressionEditor).GetMethod(name, Flags)!.Invoke(target, args);
    private static object? Field(object target, string name) => typeof(ExpressionEditor).GetField(name, Flags)!.GetValue(target);
    private static ExpressionEditor Create(IJSRuntime javascript)
    {
        ExpressionEditor editor = new(); Set(editor, "State", new DesignerState()); Set(editor, "JavaScript", javascript); Set(editor, "Value", "abc");
        Call(editor, "Open"); return editor;
    }

    /// <summary>使用故意不理取消的合成桥接，验证自有等待仍及时结束；清理只结束本测试请求。</summary>
    [Theory]
    [InlineData("cancel")][InlineData("reopen")][InlineData("dispose")][InlineData("apply")]
    public async Task DraftLifetimeEndsPendingSelectionWait(string action)
    {
        PendingJavaScript javascript = new(); using var editor = Create(javascript); List<string> commits = [];
        Set(editor, "ValueChanged", EventCallback.Factory.Create<string>(new object(), commits.Add));
        if (action == "apply") Call(editor, "EditDraft", new ChangeEventArgs { Value = "accepted" });
        Task insertion = (Task)Call(editor, "InsertAsync", "X")!;
        Exception? failure;
        try
        {
            if (action == "dispose") editor.Dispose(); else if (action == "apply") await (Task)Call(editor, "ApplyAsync")!;
            else Call(editor, action == "reopen" ? "Open" : "Cancel");
            failure = await Record.ExceptionAsync(() => insertion.WaitAsync(TimeSpan.FromSeconds(2)));
        }
        finally { javascript.CompleteAll(); await insertion; }
        Assert.Null(failure); Assert.Null(Field(editor, "_interactionError"));
        if (action == "reopen") Assert.Equal("abc", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
        else Assert.Null(Field(editor, "_draft"));
        Assert.True(Assert.Single(javascript.Tokens).CanBeCanceled); Assert.True(javascript.Tokens[0].IsCancellationRequested);
        if (action == "apply") Assert.Equal(new[] { "accepted" }, commits); else Assert.Empty(commits);
    }

    /// <summary>新草稿使用独立未取消作用域，旧取消不能使新插入失败。</summary>
    [Fact]
    public async Task ReopenedDraftHasFreshInteractionScope()
    {
        PendingJavaScript javascript = new(); using var editor = Create(javascript);
        Task old = (Task)Call(editor, "InsertAsync", "X")!; Call(editor, "Open"); await old.WaitAsync(TimeSpan.FromSeconds(2));
        Task current = (Task)Call(editor, "InsertAsync", "Y")!;
        Assert.True(javascript.Tokens[0].IsCancellationRequested); Assert.False(javascript.Tokens[1].IsCancellationRequested);
        javascript.CompleteAll(); await current; Assert.Equal("Yabc", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
    }

    /// <summary>同一页面两个编辑实例的生命周期不能相互取消。</summary>
    [Fact]
    public async Task EditorsDoNotCancelEachOther()
    {
        PendingJavaScript first = new(), second = new(); using var a = Create(first); using var b = Create(second);
        Task one = (Task)Call(a, "InsertAsync", "X")!; Task two = (Task)Call(b, "InsertAsync", "Y")!;
        try
        {
            Call(a, "Cancel"); await one.WaitAsync(TimeSpan.FromSeconds(2)); Assert.False(two.IsCompleted);
            Assert.False(Assert.Single(second.Tokens).IsCancellationRequested);
            second.CompleteAll(); await two; Assert.Equal("Yabc", Assert.IsType<DesignerExpressionDraft>(Field(b, "_draft")).Text);
        }
        finally { first.CompleteAll(); second.CompleteAll(); await Task.WhenAll(one, two); }
    }

    /// <summary>桥接自身取消但草稿仍活跃时，保留取消传播，不能按自有关闭静默吞掉。</summary>
    [Fact]
    public async Task ExternalCancellationStillPropagates()
    {
        PendingJavaScript javascript = new(); using var editor = Create(javascript); Task pending = (Task)Call(editor, "InsertAsync", "X")!;
        javascript.CancelExternally(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(Assert.Single(javascript.Tokens).IsCancellationRequested); Assert.Null(Field(editor, "_interactionError"));
    }

    /// <summary>生产AfterRender焦点等待也受同一草稿作用域控制；附着Razor但不运行真实浏览器。</summary>
    [Theory]
    [InlineData("cancel")][InlineData("reopen")][InlineData("dispose")]
    public async Task FocusWaitEndsWithDraftLifetime(string action)
    {
        PendingJavaScript javascript = new(); FocusActivator activator = new();
        using var services = new ServiceCollection().AddLogging().AddSingleton(new DesignerState()).AddSingleton<IJSRuntime>(javascript)
            .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () => await renderer.RenderComponentAsync<ExpressionEditor>(ParameterView.Empty));
        Task focus = renderer.Dispatcher.InvokeAsync(() => activator.Editor!.TriggerFocusAsync());
        try
        {
            await renderer.Dispatcher.InvokeAsync(() => { if (action == "dispose") activator.Editor!.Dispose(); else Call(activator.Editor!, action == "reopen" ? "Open" : "Cancel"); });
            await focus.WaitAsync(TimeSpan.FromSeconds(2)); Assert.Null(Field(activator.Editor!, "_interactionError"));
            Assert.True(Assert.Single(javascript.Tokens).IsCancellationRequested);
        }
        finally { javascript.CompleteAll(); await focus; }
    }

    private sealed class PendingJavaScript : IJSRuntime
    {
        private readonly List<TaskCompletionSource<bool>> _signals = [];
        /// <summary>仅记录本测试桥接收到的令牌，不读取报告或外部资源。</summary>
        public List<CancellationToken> Tokens { get; } = [];
        /// <summary>仅结束本测试创建的合成等待，不控制进程、浏览器或任何外部会话。</summary>
        public void CompleteAll() { foreach (var signal in _signals) signal.TrySetResult(true); }
        /// <summary>模拟非本草稿发起的取消。</summary>
        public void CancelExternally() { foreach (var signal in _signals) signal.TrySetCanceled(new CancellationToken(true)); }
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, CancellationToken.None, args);
        /// <inheritdoc />
        public async ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args)
        {
            TaskCompletionSource<bool> signal = new(TaskCreationOptions.RunContinuationsAsynchronously); _signals.Add(signal); Tokens.Add(token);
            await signal.Task; return typeof(T) == typeof(int[]) ? (T)(object)new[] { 0, 0 } : default!;
        }
    }
    /// <summary>让静态Razor测试显式进入生产焦点阶段，不发起真实桌面操作。</summary>
    public sealed class FocusExpression : ExpressionEditor
    {
        /// <inheritdoc />
        protected override void OnInitialized() => typeof(ExpressionEditor).GetMethod("Open", Flags)!.Invoke(this, null);
        /// <summary>进入生产焦点阶段。</summary>
        public Task TriggerFocusAsync() => base.OnAfterRenderAsync(false);
    }
    private sealed class FocusActivator : IComponentActivator
    {
        /// <summary>保存已附着组件以核对生命周期。</summary>
        public FocusExpression? Editor { get; private set; }
        /// <inheritdoc />
        public IComponent CreateInstance(Type type) => type == typeof(ExpressionEditor) ? Editor = new FocusExpression() : (IComponent)Activator.CreateInstance(type)!;
    }
}
