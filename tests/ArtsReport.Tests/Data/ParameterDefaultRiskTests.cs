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

namespace ArtsReport.Tests.Data;

/// <summary>默认值类型解析后只提示真实非法声明值，不回显值或继续发布旧文本风险。</summary>
public sealed class ParameterDefaultRiskTests
{
    private static ReportDocument Report(string type) => new() { Parameters = [new() { Name = "P", DataType = type, DefaultValue = "SYNTHETIC_DO_NOT_ECHO" }] };

    /// <summary>常用非文本类型、命名空间前缀及可空后缀共用解析器校验，非法内容不进入诊断。</summary>
    [Theory]
    [InlineData("Decimal")][InlineData("System.Int32")][InlineData("boolean")]
    [InlineData("System.Double?")][InlineData("DateTime")][InlineData("Guid")]
    public void KnownScalarTypesWarnWithoutEchoingValue(string type)
    {
        var issue = Assert.Single(DesignerExpressionReferences.DescribeDefaultParameterRisks(Report(type), "[Parameters.P]"));
        Assert.True(issue.IsError); Assert.Equal("PARAMETER_DEFAULT_INVALID", issue.Code);
        Assert.Equal("Parameters.P", issue.Reference); Assert.Contains("默认值不符合声明类型", issue.Message);
        Assert.DoesNotContain("SYNTHETIC_DO_NOT_ECHO", issue.Message);
    }

    /// <summary>文本与Object保留原文，不因数值形状的文本值误报；未知非空类型在核心中明确失败。</summary>
    [Theory]
    [InlineData("String")][InlineData("System.String")][InlineData("Object")]
    public void TextAndUnknownTypesDoNotInventRisk(string type)
        => Assert.Empty(DesignerExpressionReferences.DescribeDefaultParameterRisks(Report(type), "[Parameters.P]"));

    /// <summary>未引用、null默认值、字面量/注释和字段中的Parameters形状不当成参数风险。</summary>
    [Fact]
    public void OnlyActualReferencedNonNullDefaultsAreReported()
    {
        var report = Report("Decimal"); report.Parameters.Add(new() { Name = "Null", DataType = "Boolean" });
        foreach (string expression in new[] { "true", "[Parameters.Null]", "[Parameters.Missing]", "\"Parameters.P\"", "true /* Parameters.P */", "[Fields.Parameters.P]" })
            Assert.Empty(DesignerExpressionReferences.DescribeDefaultParameterRisks(report, expression));
    }

    /// <summary>父子完整路径与大小写去重共用原扫描规则，不按显示名或叶名猜。</summary>
    [Fact]
    public void NestedPathsAreExactAndDeduplicated()
    {
        ReportDocument report = new() { Parameters = [new() { Name = "Group", Parameters = [new() { Name = "Offset", DisplayName = "显示名", DataType = "Int32", DefaultValue = "SYNTHETIC_DO_NOT_ECHO" }] }] };
        var issue = Assert.Single(DesignerExpressionReferences.DescribeDefaultParameterRisks(report, "[Parameters.Group.Offset] + [Parameters.group.offset]"));
        Assert.Equal("Parameters.Group.Offset", issue.Reference);
        Assert.Empty(DesignerExpressionReferences.DescribeDefaultParameterRisks(report, "[Parameters.Offset] + [Parameters.显示名]"));
    }

    /// <summary>真实普通/Matrix fx不再显示旧文本风险，数值默认算术为7，String仍精确拼接为34。</summary>
    [Theory]
    [InlineData(false, "Decimal", false)][InlineData(false, "String", false)][InlineData(true, "Decimal", false)]
    public async Task ActualFxShowsRiskWithoutChangingTrial(bool matrixMode, string type, bool warning)
    {
        DesignerState state = new(); state.Report.Parameters.Add(new() { Name = "Offset", DataType = type, DefaultValue = "4" });
        DesignerMatrixConditionContext? context = null;
        if (matrixMode)
        {
            MatrixObject matrix = new() { Name = "Matrix1", Appearance = new() }; var band = state.Report.Pages[0].Bands[0];
            band.Components.Add(matrix); state.SelectBand(band); state.SelectComponent(matrix);
            context = new(matrix, matrix.Appearance.Detail.Detail, matrix.Appearance.Detail, "Appearance/Detail/Detail");
        }
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>()
            .AddSingleton<IComponentActivator, TrialActivator>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<ExpressionEditor>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Value"] = matrixMode ? "Value + [Parameters.Offset] > 10" : "3 + [Parameters.Offset]", ["MatrixConditionContext"] = context }))).ToHtmlString()));
        Assert.Equal(warning, html.Contains("默认值仍以文本加载", StringComparison.Ordinal));
        Assert.DoesNotContain("expression-sample", html);
        Assert.DoesNotContain("用脱敏样例试算", html);
        var trial = matrixMode
            ? await DesignerExpressionSample.EvaluateMatrixConditionAsync(state.Report, "Matrix1", "Value + [Parameters.Offset] > 10", "{\"AggregateValue\":7,\"RowIndex\":0,\"ColumnIndex\":0}")
            : await DesignerExpressionSample.EvaluateAsync(state.Report, null, "3 + [Parameters.Offset]", "{}");
        Assert.True(trial.Succeeded);
        if (!matrixMode) Assert.Equal(type == "String" ? "34" : "7", trial.DisplayValue);
        object? actual = ReportParameterBag.FromDefinitions(state.Report.Parameters).Get("Offset");
        if (type == "String") Assert.Equal("4", Assert.IsType<string>(actual)); else Assert.Equal(4m, Assert.IsType<decimal>(actual));
    }

    /// <summary>后台启动真实草稿；不模拟桌面鼠标，不读业务数据。</summary>
    public sealed class TrialExpression : ExpressionEditor
    {
        private bool _started;
        /// <inheritdoc />
        protected override void OnParametersSet()
        {
            base.OnParametersSet();
            if (_started) return; _started = true; const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ExpressionEditor).GetMethod("Open", flags)!.Invoke(this, null);
        }
    }
    private sealed class TrialActivator : IComponentActivator
    {
        /// <inheritdoc />
        public IComponent CreateInstance(Type type) => type == typeof(ExpressionEditor) ? new TrialExpression() : (IComponent)Activator.CreateInstance(type)!;
    }
    private sealed class NoOpJavaScript : IJSRuntime
    {
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
