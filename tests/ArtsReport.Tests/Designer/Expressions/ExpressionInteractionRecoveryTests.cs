using System.Reflection;
using System.Net;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>选区桥接异常只影响当前插入，不丢草稿或把敏感脚本错误正文带到属性面板。</summary>
public sealed class ExpressionInteractionRecoveryTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Set(object target, string name, object? value) => target.GetType().GetProperty(name, Flags)!.SetValue(target, value);
    private static object? Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Flags)!.Invoke(target, args);
    private static object? Field(object target, string name) => typeof(ExpressionEditor).GetField(name, Flags)!.GetValue(target);
    private static ExpressionEditor Create(IJSRuntime javascript)
    {
        ExpressionEditor editor = new(); Set(editor, "State", new DesignerState()); Set(editor, "JavaScript", javascript); Set(editor, "Value", "abc");
        Call(editor, "Open"); return editor;
    }

    /// <summary>空/短选区回执不能成为未处理异常，也不能猜位置插入；原草稿保持。</summary>
    [Theory]
    [InlineData("null")][InlineData("empty")][InlineData("short")][InlineData("long")]
    [InlineData("negative")][InlineData("reverse")][InlineData("beyond")]
    public async Task MalformedSelectionPreservesDraft(string kind)
    {
        int[]? selection = kind switch { "null" => null, "empty" => [], "short" => [0], "long" => [0, 1, 2], "negative" => [-1, 0], "reverse" => [2, 1], _ => [0, 4] };
        var editor = Create(new SelectionJavaScript(selection));
        Exception? failure = await Record.ExceptionAsync(() => (Task)Call(editor, "InsertAsync", "new")!);
        Assert.Null(failure); Assert.Equal("abc", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
    }

    /// <summary>浏览器函数不可用时保留草稿，明确提示且不回显脚本错误负载。</summary>
    [Theory]
    [InlineData("js")][InlineData("json")]
    public async Task JavaScriptFailureBecomesNonSensitiveLocalHint(string kind)
    {
        var editor = Create(new FailingJavaScript(kind));
        Assert.Null(await Record.ExceptionAsync(() => (Task)Call(editor, "InsertAsync", "new")!));
        Assert.Equal("abc", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text);
        string error = Assert.IsType<string>(Field(editor, "_interactionError")); Assert.Contains("草稿", error); Assert.DoesNotContain("DO_NOT_ECHO", error);
    }

    /// <summary>正常选区仍可替换，失败后换为可用桥接即可重试，草稿操作不直接提交模型。</summary>
    [Fact]
    public async Task ValidRetryClearsHintWithoutModelCommit()
    {
        var editor = Create(new FailingJavaScript()); int commits = 0;
        Set(editor, "ValueChanged", EventCallback.Factory.Create<string>(new object(), _ => commits++));
        await (Task)Call(editor, "InsertAsync", "X")!; Assert.NotNull(Field(editor, "_interactionError"));
        Set(editor, "JavaScript", new SelectionJavaScript([1, 2])); await (Task)Call(editor, "InsertAsync", "X")!;
        Assert.Equal("aXc", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text); Assert.Null(Field(editor, "_interactionError")); Assert.Equal(0, commits);
    }

    /// <summary>等待选区期间继续输入，迟到坐标不能替换新内容。</summary>
    [Fact]
    public async Task EditedTextRejectsLateSelection()
    {
        DelayedJavaScript javascript = new(); var editor = Create(javascript);
        Task insertion = (Task)Call(editor, "InsertAsync", "X")!; Call(editor, "EditDraft", new ChangeEventArgs { Value = "new content" });
        javascript.Reply.SetResult([0, 1]); await insertion;
        Assert.Equal("new content", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text); Assert.Contains("草稿已变化", Assert.IsType<string>(Field(editor, "_interactionError")));
    }

    /// <summary>旧请求失败不能把错误贴到取消后重新打开的新草稿。</summary>
    [Fact]
    public async Task LateFailureDoesNotPaintNewDraft()
    {
        DelayedJavaScript javascript = new(); var editor = Create(javascript); Task insertion = (Task)Call(editor, "InsertAsync", "X")!;
        Call(editor, "Cancel"); Call(editor, "Open"); javascript.Reply.SetException(new JSException("DO_NOT_ECHO")); await insertion;
        Assert.Equal("abc", Assert.IsType<DesignerExpressionDraft>(Field(editor, "_draft")).Text); Assert.Null(Field(editor, "_interactionError"));
    }

    /// <summary>释放编辑实例后迟到回执或过期输入不能重开草稿。</summary>
    [Fact]
    public async Task DisposedEditorRejectsLateReplyAndInput()
    {
        DelayedJavaScript javascript = new(); var editor = Create(javascript); Task insertion = (Task)Call(editor, "InsertAsync", "X")!;
        editor.Dispose();
        javascript.Reply.SetResult([0, 1]); await insertion; Call(editor, "Open");
        Assert.Null(Field(editor, "_draft")); Assert.Null(Field(editor, "_interactionError"));
    }

    /// <summary>只恢复已知浏览器/桥接解析失败；取消和未知产品故障仍传播，不能吞掉真实问题。</summary>
    [Theory]
    [InlineData("cancel")][InlineData("other")]
    public async Task CancellationAndUnknownFailuresStillPropagate(string kind)
    {
        var editor = Create(new FailingJavaScript(kind)); var error = await Record.ExceptionAsync(() => (Task)Call(editor, "InsertAsync", "X")!);
        if (kind == "cancel") Assert.IsAssignableFrom<OperationCanceledException>(error); else Assert.IsType<InvalidOperationException>(error);
    }

    /// <summary>真实附着的Razor在焦点失败后显示局部提示且不循环重试，草稿保留；后台渲染不代替GUI。</summary>
    [Theory]
    [InlineData("js")][InlineData("json")]
    public async Task FocusFailureRendersOnceWithoutRetryLoop(string kind)
    {
        FailingJavaScript javascript = new(kind); FocusActivator activator = new();
        using var services = new ServiceCollection().AddLogging().AddSingleton(new DesignerState()).AddSingleton<IJSRuntime>(javascript)
            .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var root = await renderer.Dispatcher.InvokeAsync(async () => await renderer.RenderComponentAsync<ExpressionEditor>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Value"] = "abc" })));
        await renderer.Dispatcher.InvokeAsync(() => activator.Editor!.TriggerFocusAsync());
        string html = await renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(root.ToHtmlString()));
        Assert.Contains("无法自动定位光标", html); Assert.DoesNotContain("DO_NOT_ECHO", html);
        Assert.Equal("abc", Assert.IsType<DesignerExpressionDraft>(Field(activator.Editor!, "_draft")).Text);
        await renderer.Dispatcher.InvokeAsync(() => activator.Editor!.TriggerFocusAsync()); Assert.Equal(1, javascript.Calls);
    }

    private sealed class SelectionJavaScript(int[]? selection) : IJSRuntime
    {
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult((T)(object)selection!);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
    private sealed class FailingJavaScript(string kind = "js") : IJSRuntime
    {
        /// <summary>仅计数合成桥接调用。</summary>
        public int Calls { get; private set; }
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            Calls++;
            throw kind switch { "json" => new System.Text.Json.JsonException("DO_NOT_ECHO_PAYLOAD"), "cancel" => new OperationCanceledException(),
                "other" => new InvalidOperationException("Unknown product failure"), _ => new JSException("DO_NOT_ECHO_SCRIPT_PAYLOAD") };
        }
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
    private sealed class DelayedJavaScript : IJSRuntime
    {
        /// <summary>只延迟合成回执，不运行浏览器。</summary>
        public TaskCompletionSource<int[]> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => new((Task<T>)(object)Reply.Task);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
    /// <summary>附着真实渲染器后触发生产AfterRender，不使用真实桌面。</summary>
    public sealed class FocusExpression : ExpressionEditor
    {
        /// <inheritdoc />
        protected override void OnInitialized() => typeof(ExpressionEditor).GetMethod("Open", Flags)!.Invoke(this, null);
        /// <summary>触发正式焦点阶段。</summary>
        public Task TriggerFocusAsync() => base.OnAfterRenderAsync(false);
    }
    private sealed class FocusActivator : IComponentActivator
    {
        /// <summary>保留已附着测试编辑器以核对正式生命周期。</summary>
        public FocusExpression? Editor { get; private set; }
        /// <inheritdoc />
        public IComponent CreateInstance(Type type) => type == typeof(ExpressionEditor) ? Editor = new FocusExpression() : (IComponent)Activator.CreateInstance(type)!;
    }
}
