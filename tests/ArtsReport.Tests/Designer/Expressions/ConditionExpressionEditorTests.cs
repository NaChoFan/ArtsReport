using ArtsReport.Tests.Fixtures;
using System.Net;
using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>普通条件复用真实fx组件，草稿和父报告/选择归属校验防止迟到提交；后台组件测试不代替GUI。</summary>
public sealed class ConditionExpressionEditorTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static (DesignerState State, TextObject Text) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Host", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "HostOnly", DataType = "Decimal" }] });
        state.Report.DataSources.Add(new() { Name = "Own", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "OwnOnly" }] });
        TextObject text = new() { Width = 60, Height = 5, Text = "正常", ConditionalFormats = [new() { Condition = "false" }] };
        var band = new ReportBand { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Host", Height = 20, Components = [text] };
        page.Bands.Add(band); state.SelectBand(band); state.SelectComponent(text); return (state, text);
    }

    private static void Set(object component, string name, object? value) => component.GetType().GetProperty(name, Private)!.SetValue(component, value);
    private static object? Call(object component, string name, params object[] args) => component.GetType().GetMethod(name, Private)!.Invoke(component, args);
    private static CellConditionalFormatEditor Editor(List<ReportConditionalFormat> rules, Action<List<ReportConditionalFormat>> changed)
    {
        CellConditionalFormatEditor editor = new(); Set(editor, "Value", rules);
        Set(editor, "ValueChanged", EventCallback.Factory.Create(new object(), changed)); return editor;
    }

    /// <summary>真实Razor的普通条件fx能显示Host字段和边界；禁用角色不开放普通行fx试算。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task RealConditionEditorRendersFxAndHostCandidates(bool enabled)
    {
        var (state, text) = Create();
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>()
            .AddSingleton<IComponentActivator, OpenActivator>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<CellConditionalFormatEditor>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Value"] = text.ConditionalFormats, ["UseExpressionEditor"] = true, ["Enabled"] = enabled,
                ["DataSourceName"] = "Host", ["ContextDescription"] = "宿主行；条件必须返回布尔值。" }));
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        if (enabled)
        {
            Assert.Contains("当前数据源：Host", html); Assert.Contains("[Host.HostOnly]", html); Assert.DoesNotContain("[Own.OwnOnly]", html);
            Assert.DoesNotContain("脱敏样例试算", html); Assert.DoesNotContain("expression-sample", html); Assert.Contains("条件须返回真/假", html);
        }
        else Assert.DoesNotContain("expression-open", html);
    }

    /// <summary>实际属性面板的Chart自身与Table/Cell条件使用Host，表格正文和条件编辑器同时出现不发生key冲突。</summary>
    [Theory]
    [InlineData("chart")][InlineData("table")]
    public async Task InspectorConditionUsesHostNotOwn(string kind)
    {
        var (state, text) = Create();
        ReportComponent component = kind == "chart" ? new ChartObject { Width = 80, Height = 20, DataSourceName = "Own",
            CategoryExpression = "[Fields.OwnOnly]", ValueExpression = "1", ConditionalFormats = text.ConditionalFormats }
            : new TableObject { Width = 60, Height = 8, ConditionalFormats = text.ConditionalFormats,
                Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [new() { Text = "正常", ConditionalFormats = [new() { Condition = "false" }] }] }] };
        state.Report.Pages[0].Bands[0].Components[0] = component; state.SelectComponent(component);
        if (component is TableObject table) state.SelectTableCell(table, table.Rows[0].Cells[0]);
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>()
            .AddSingleton<IComponentActivator, OpenActivator>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<PropertyInspector>()).ToHtmlString()));
        int search = 0, count = 0, start;
        while ((start = html.IndexOf("<strong>触发条件（成立时生效）", search, StringComparison.Ordinal)) >= 0)
        {
            int end = html.IndexOf("</section>", start, StringComparison.Ordinal); Assert.True(end > start);
            string condition = html[start..end]; Assert.Contains("当前数据源：Host", condition);
            Assert.Contains("[Host.HostOnly]", condition); Assert.DoesNotContain("[Own.OwnOnly]", condition);
            count++; search = end;
        }
        Assert.Equal(kind == "table" ? 2 : 1, count);
    }

    /// <summary>确认只复制并修改目标规则，原列表与其他样式保持，不直接写父对象。</summary>
    [Fact]
    public async Task FxCommitCopiesOneRule()
    {
        List<ReportConditionalFormat> rules = [new() { Condition = "false", Background = "#abcdef" }]; List<ReportConditionalFormat>? captured = null;
        var editor = Editor(rules, values => captured = values);
        await (Task)Call(editor, "CommitExpressionAsync", (rules, rules[0], 0, rules[0].Condition), "[Fields.HostOnly] > 1")!;
        Assert.NotNull(captured); Assert.NotSame(rules, captured); Assert.NotSame(rules[0], captured[0]);
        Assert.Equal("false", rules[0].Condition); Assert.Equal("[Fields.HostOnly] > 1", captured[0].Condition); Assert.Equal("#abcdef", captured[0].Background);
    }

    /// <summary>列表替换、规则替换/移动/删除或禁用后，原草稿不可提交给当前同位置规则。</summary>
    [Theory]
    [InlineData("list")][InlineData("rule")][InlineData("move")][InlineData("remove")][InlineData("disable")][InlineData("condition")]
    public async Task StaleRuleDraftIsRejected(string change)
    {
        List<ReportConditionalFormat> rules = [new() { Condition = "original" }, new() { Condition = "other" }]; var rule = rules[0]; int calls = 0;
        var editor = Editor(rules, _ => calls++);
        var origin = (rules, rule, 0, rule.Condition);
        switch (change)
        {
            case "list": Set(editor, "Value", new List<ReportConditionalFormat> { new() }); break;
            case "rule": rules[0] = new(); break;
            case "move": (rules[0], rules[1]) = (rules[1], rules[0]); break;
            case "remove": rules.Clear(); break;
            case "condition": rule.Condition = "edited"; break;
            default: Set(editor, "Enabled", false); break;
        }
        await (Task)Call(editor, "CommitExpressionAsync", origin, "changed")!; Assert.Equal(0, calls); Assert.Equal(change == "condition" ? "edited" : "original", rule.Condition);
    }

    /// <summary>父级原值、源或报告变化后共用fx草稿撤销，避免重渲染更新回调后让旧草稿借新上下文提交。</summary>
    [Theory]
    [InlineData("value")][InlineData("source")][InlineData("report")][InlineData("context")][InlineData("sample-kind")]
    public async Task SharedFxDraftInvalidatesChangedContext(string change)
    {
        var (state, _) = Create(); ExpressionEditor editor = new(); int calls = 0;
        Set(editor, "State", state); Set(editor, "Value", "false"); Set(editor, "DataSourceName", "Host");
        Set(editor, "ValueChanged", EventCallback.Factory.Create<string>(new object(), _ => calls++));
        Call(editor, "Open"); Call(editor, "EditDraft", new ChangeEventArgs { Value = "true" });
        if (change == "value") Set(editor, "Value", "changed"); else if (change == "source") Set(editor, "DataSourceName", "Own");
        else if (change == "context") Set(editor, "ContextDescription", "changed");
        else if (change == "sample-kind") Set(editor, "RequireBooleanSample", true); else state.NewReport();
        Call(editor, "OnParametersSet"); await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal(0, calls); Assert.Null(typeof(ExpressionEditor).GetField("_draft", Private)!.GetValue(editor));
    }

    /// <summary>等待浏览器返回插入位置期间原值变化，迟到位置不能插入新草稿或对已撤草稿抛空引用。</summary>
    [Fact]
    public async Task LateInsertionDoesNotBorrowChangedDraft()
    {
        var (state, _) = Create(); ExpressionEditor editor = new(); DelayedJavaScript javascript = new();
        Set(editor, "State", state); Set(editor, "JavaScript", javascript); Set(editor, "Value", "false");
        Call(editor, "Open"); Task insert = (Task)Call(editor, "InsertAsync", "true")!;
        Set(editor, "Value", "changed"); Call(editor, "OnParametersSet"); javascript.Position.SetResult([0, 0]); await insert;
        Assert.Null(typeof(ExpressionEditor).GetField("_draft", Private)!.GetValue(editor));
    }

    /// <summary>父面板回执绑定原报告和选择，即使同一对象重新挂到新报告也不能借旧报告回执。</summary>
    [Fact]
    public void ParentComponentGuardRejectsSelectionAndReportChanges()
    {
        var (state, text) = Create(); var owner = state.Report; PropertyInspector panel = new(); Set(panel, "State", state);
        List<ReportConditionalFormat> accepted = [new() { Condition = "true" }]; Call(panel, "CommitComponentConditions", owner, text, accepted);
        Assert.Equal("true", text.ConditionalFormats[0].Condition);
        state.SelectReport(); Call(panel, "CommitComponentConditions", owner, text, new List<ReportConditionalFormat>()); Assert.Single(text.ConditionalFormats);
        state.SelectComponent(text); state.Report.Pages[0].Bands[0].Components.Remove(text);
        Call(panel, "CommitComponentConditions", owner, text, new List<ReportConditionalFormat>()); Assert.Single(text.ConditionalFormats);
        state.NewReport(); state.Report.Pages[0].Bands[0].Components.Add(text); state.SelectBand(state.Report.Pages[0].Bands[0]); state.SelectComponent(text);
        Call(panel, "CommitComponentConditions", owner, text, new List<ReportConditionalFormat>()); Assert.Single(text.ConditionalFormats);
    }

    /// <summary>单元格切换后迟到草稿不能覆盖新选格，合法回执仍沿原单元格条件入口。</summary>
    [Fact]
    public void ParentCellGuardRejectsDifferentSelection()
    {
        var (state, _) = Create(); TableCell first = new(), second = new();
        TableObject table = new() { Columns = [new() { Width = 20 }, new() { Width = 20 }], Rows = [new() { Height = 8, Cells = [first, second] }] };
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectTableCell(table, first);
        PropertyInspector panel = new(); Set(panel, "State", state); List<ReportConditionalFormat> rules = [new() { Condition = "true" }];
        Call(panel, "CommitCellConditions", state.Report, table, first, rules); Assert.Single(first.ConditionalFormats);
        state.SelectTableCell(table, second); Call(panel, "CommitCellConditions", state.Report, table, first, rules); Assert.Empty(second.ConditionalFormats);
        table.Rows[0].Cells[1] = new(); Call(panel, "CommitCellConditions", state.Report, table, second, rules); Assert.Empty(second.ConditionalFormats);
    }

    /// <summary>真实fx草稿可应用到正式条件Setter并支持撤销重做，且测试样例不进入模板保存点。</summary>
    [Fact]
    public async Task ActualDraftSampleAndApplyUseExistingPipeline()
    {
        var (state, text) = Create(); var rules = text.ConditionalFormats;
        PropertyInspector panel = new(); Set(panel, "State", state);
        var condition = Editor(rules, values => Call(panel, "CommitComponentConditions", state.Report, text, values));
        var origin = (rules, rules[0], 0, rules[0].Condition);
        ExpressionEditor expression = new(); Set(expression, "State", state); Set(expression, "DataSourceName", "Host"); Set(expression, "Value", rules[0].Condition);
        Set(expression, "ValueChanged", EventCallback.Factory.Create<string>(new object(), value => (Task)Call(condition, "CommitExpressionAsync", origin, value)!));
        Call(expression, "Open"); Call(expression, "EditDraft", new ChangeEventArgs { Value = "true" }); Call(expression, "Cancel");
        Assert.Equal("false", text.ConditionalFormats[0].Condition);
        var result = await DesignerExpressionSample.EvaluateConditionAsync(state.Report, "Host", "[Fields.HostOnly] > 1", "{\"HostOnly\":3}");
        Assert.True(result.Succeeded);
        Assert.Equal("true", result.DisplayValue, ignoreCase: true);
        Call(expression, "Open"); Call(expression, "EditDraft", new ChangeEventArgs { Value = "[Fields.HostOnly] > 1" });
        await (Task)Call(expression, "ApplyAsync")!; Assert.Equal("[Fields.HostOnly] > 1", text.ConditionalFormats[0].Condition);
        Assert.DoesNotContain("{\"HostOnly\":3}", await state.CaptureSavePointAsync());
        await state.UndoAsync(); Assert.Equal("false", Assert.IsType<TextObject>(state.Report.Pages[0].Bands[0].Components[0]).ConditionalFormats[0].Condition);
        await state.RedoAsync(); Assert.Equal("[Fields.HostOnly] > 1", Assert.IsType<TextObject>(state.Report.Pages[0].Bands[0].Components[0]).ConditionalFormats[0].Condition);
    }

    /// <summary>后台打开实际fx组件以检查生成标记，不模拟鼠标或运行浏览器脚本。</summary>
    public sealed class OpenExpression : ExpressionEditor
    {
        /// <inheritdoc />
        protected override void OnInitialized() => typeof(ExpressionEditor).GetMethod("Open", Private)!.Invoke(this, null);
    }
    private sealed class OpenActivator : IComponentActivator
    {
        /// <inheritdoc />
        public IComponent CreateInstance(Type type) => type == typeof(ExpressionEditor) ? new OpenExpression() : (IComponent)Activator.CreateInstance(type)!;
    }
    private sealed class NoOpJavaScript : IJSRuntime
    {
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
    private sealed class DelayedJavaScript : IJSRuntime
    {
        /// <summary>只延迟合成选区回执，不运行浏览器脚本。</summary>
        public TaskCompletionSource<int[]> Position { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => new((Task<T>)(object)Position.Task);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
