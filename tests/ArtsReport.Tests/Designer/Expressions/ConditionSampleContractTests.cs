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

/// <summary>条件试算按实际bool值判断，不从格式化文字或真假转换猜类型；通用试算保持原行为。</summary>
public sealed class ConditionSampleContractTests
{
    private static ReportDocument Report() => new() { DataSources = [new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行",
        Fields = [new() { Name = "Flag", DataType = "Boolean" }, new() { Name = "Amount", DataType = "Decimal" }] }] };

    /// <summary>数字、null、字符串true/false及数值函数不是bool；通用表达式仍可正常显示这些值。</summary>
    [Theory]
    [InlineData("1")][InlineData("null")][InlineData("\"true\"")][InlineData("\"false\"")][InlineData("\"\"")][InlineData("Len(\"abc\")")]
    public async Task NonBooleanFailsOnlyConditionMode(string expression)
    {
        var report = Report(); var generic = await DesignerExpressionSample.EvaluateAsync(report, "Rows", expression, "{}");
        Assert.True(generic.Succeeded);
        var condition = await DesignerExpressionSample.EvaluateConditionAsync(report, "Rows", expression, "{}");
        Assert.False(condition.Succeeded); Assert.Null(condition.DisplayValue); Assert.Contains("布尔值", condition.Error);
    }

    /// <summary>实际true与false都属于成功试算，false不被误当成执行失败。</summary>
    [Theory]
    [InlineData("true")][InlineData("false")]
    public async Task BothBooleanValuesSucceed(string expression)
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", expression, "{}");
        Assert.True(result.Succeeded); Assert.Equal(expression, result.DisplayValue, ignoreCase: true); Assert.Null(result.Error);
    }

    /// <summary>显式JSON架构解析后的bool字段不经文本猜测，仍沿统一字段转换和单次求值。</summary>
    [Theory]
    [InlineData("true")][InlineData("false")]
    public async Task ExplicitJsonBooleanFieldSatisfiesContract(string value)
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", "[Fields.Flag]", "{\"Flag\":" + value + "}");
        Assert.True(result.Succeeded); Assert.Equal(value, result.DisplayValue, ignoreCase: true);
    }

    /// <summary>条件入口沿原取消契约传播预取消，不将取消包装成布尔错误。</summary>
    [Fact]
    public async Task CancellationStillPropagates()
    {
        using CancellationTokenSource cancellation = new(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", "true", "{}", cancellation.Token));
    }

    /// <summary>新条件入口不扩大安全语法，不编译或执行任意C#/文件调用。</summary>
    [Fact]
    public async Task UnsafeCallsRemainRejected()
    {
        var result = await DesignerExpressionSample.EvaluateConditionAsync(Report(), "Rows", "System.IO.File.ReadAllText(\"DO_NOT_READ\")", "{}");
        Assert.False(result.Succeeded); Assert.Null(result.DisplayValue);
    }

    /// <summary>真实普通条件子组件传递布尔模式标记，且不在界面上显示测试用样例试算区。</summary>
    [Fact]
    public async Task ActualConditionFxDisplaysNonBooleanFailure()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); state.Report.DataSources.Add(Report().DataSources[0]);
        var activator = new SampleActivator();
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>()
            .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<CellConditionalFormatEditor>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Value"] = new List<ReportConditionalFormat> { new() { Condition = "1" } }, ["UseExpressionEditor"] = true, ["DataSourceName"] = "Rows" }));
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        Assert.True(activator.Editor?.RequireBooleanSample);
        Assert.DoesNotContain("expression-sample", html);
        Assert.DoesNotContain("用脱敏样例试算", html);
        Assert.DoesNotContain("样例结果：", html);
    }

    /// <summary>后台启动真实草稿，渲染实际状态，不模拟浏览器鼠标或执行脚本。</summary>
    public sealed class SampleExpression : ExpressionEditor
    {
        private bool _started;
        /// <inheritdoc />
        protected override void OnParametersSet()
        {
            base.OnParametersSet();
            if (_started) return; _started = true;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ExpressionEditor).GetMethod("Open", flags)!.Invoke(this, null);
        }
    }
    private sealed class SampleActivator : IComponentActivator
    {
        public SampleExpression? Editor { get; private set; }
        /// <inheritdoc />
        public IComponent CreateInstance(Type type) => type == typeof(ExpressionEditor) ? Editor = new SampleExpression() : (IComponent)Activator.CreateInstance(type)!;
    }
    private sealed class NoOpJavaScript : IJSRuntime
    {
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
