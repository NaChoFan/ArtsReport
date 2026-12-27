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

/// <summary>普通行表达式编辑器候选与样例复用真实记录源，不读取SQL或混合多根字段。</summary>
public sealed class DesignerRowEditorContextTests
{
    private static (DesignerState State, ReportBand Root, ReportBand Target) Create(ReportBandKind kind, bool nested = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "Real", DataType = "Decimal" }] });
        state.Report.DataSources.Add(new() { Name = "Other", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [new() { Name = "Decoy" }] });
        ReportBand root = new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 10 };
        ReportBand target = new() { Name = "Target", Kind = kind, DataSourceName = "Other", ParentBandName = nested ? "Middle" : "Data1", Height = 10 };
        page.Bands.Add(root);
        if (nested) page.Bands.Add(new() { Name = "Middle", Kind = ReportBandKind.Child, ParentBandName = "Data1", DataSourceName = "Other", Height = 10 });
        page.Bands.Add(target); state.SelectBand(target); return (state, root, target);
    }

    /// <summary>直接/递归子带字段候选、引用检查及显式JSON样例都使用Rows，不执行配置SQL或改模板。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ChildCandidatesAndSampleFollowParent(bool nested)
    {
        var (state, _, _) = Create(ReportBandKind.Child, nested); string before = await state.CaptureSavePointAsync();
        var context = state.GetSelectedRowExpressionContext(); Assert.Equal("Rows", context.DataSourceName); Assert.Contains("父数据带", context.Description);
        var candidates = DesignerExpressionCatalog.Build(state.Report, context.DataSourceName);
        Assert.Contains(candidates, item => item.Snippet == "[Rows.Real]"); Assert.DoesNotContain(candidates, item => item.Snippet == "[Other.Decoy]");
        Assert.Empty(DesignerExpressionReferences.Check(state.Report, context.DataSourceName, "[Fields.Real]"));
        var result = await DesignerExpressionSample.EvaluateAsync(state.Report, context.DataSourceName, "[Fields.Real] + 1", """{"Real":7}""");
        Assert.True(result.Succeeded, result.Error); Assert.Equal("8", result.DisplayValue);
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>单根组头/组尾可以提供唯一源的候选，但说明实际分组行仍须完整预览。</summary>
    [Theory]
    [InlineData(ReportBandKind.GroupHeader)][InlineData(ReportBandKind.GroupFooter)]
    public void SingleGroupSourceIsExplicitAndBounded(ReportBandKind kind)
    {
        var (state, _, _) = Create(kind); var context = state.GetSelectedRowExpressionContext();
        Assert.Equal("Rows", context.DataSourceName); Assert.Contains("完整预览", context.Description);
    }

    /// <summary>多个不同根源不混合字段，字段试算明确拒绝未知源；同源多个根仍可确定唯一内部源。</summary>
    [Fact]
    public async Task MultipleGroupSourcesDoNotPretendOneRow()
    {
        var (state, _, _) = Create(ReportBandKind.GroupHeader);
        var second = new ReportBand { Name = "Data2", Kind = ReportBandKind.Data, DataSourceName = "Other", Height = 10 }; state.Report.Pages[0].Bands.Add(second);
        var context = state.GetSelectedRowExpressionContext(); Assert.Null(context.DataSourceName); Assert.Contains("多个根数据源", context.Description);
        Assert.DoesNotContain(DesignerExpressionCatalog.Build(state.Report, context.DataSourceName), item => item.Category == "字段");
        Assert.False((await DesignerExpressionSample.EvaluateAsync(state.Report, context.DataSourceName, "[Fields.Real]", """{"Real":7}""")).Succeeded);
        second.DataSourceName = "Rows"; Assert.Equal("Rows", state.GetSelectedRowExpressionContext().DataSourceName);
    }

    /// <summary>无效父链或已经移出的选中带不能沿自身Other源继续给字段候选。</summary>
    [Fact]
    public void InvalidOrRemovedBandDoesNotBorrowSource()
    {
        var (state, _, target) = Create(ReportBandKind.Child); target.ParentBandName = "Missing";
        Assert.Null(state.GetSelectedRowExpressionContext().DataSourceName);
        Assert.Contains("父链", state.GetSelectedRowExpressionContext().Description);
        state.Report.Pages[0].Bands.Remove(target); Assert.Null(state.GetSelectedRowExpressionContext().DataSourceName);
    }

    /// <summary>真实打开的表达式组件显示父源候选及边界说明，不用静态字符串替代Razor；不是GUI验收。</summary>
    [Fact]
    public async Task OpenEditorRendersResolvedContext()
    {
        var (state, _, _) = Create(ReportBandKind.Child); var context = state.GetSelectedRowExpressionContext();
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<OpenEditor>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(ExpressionEditor.DataSourceName)] = context.DataSourceName, [nameof(ExpressionEditor.ContextDescription)] = context.Description }));
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        Assert.Contains("当前数据源：Rows", html); Assert.Contains("父数据带 Data1", html);
        Assert.Contains("[Rows.Real]", html); Assert.DoesNotContain("[Other.Decoy]", html);
    }

    /// <summary>后台直接打开实际组件草稿，不模拟鼠标或执行浏览器脚本。</summary>
    public sealed class OpenEditor : ExpressionEditor
    {
        /// <inheritdoc />
        protected override void OnInitialized() => typeof(ExpressionEditor).GetMethod("Open", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null);
    }

    private sealed class NoOpJavaScript : IJSRuntime
    {
        /// <summary>后台渲染不执行脚本，返回默认值。</summary>
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        /// <summary>后台取消作用域同样不执行脚本。</summary>
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
