using ArtsReport.Tests.Fixtures;
using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>将跨页实证边界作为提示显示，不更改分页行为、严重性或组件定位。</summary>
public sealed class DesignerBandContextWarningTests
{
    private static (DesignerState State, TextObject Text) Create(ReportBandKind kind, bool repeat = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[]", Fields = [new() { Name = "Name" }] });
        TextObject text = new() { Name = "ContextText", Width = 60, Height = 4, Text = "[Fields.Name]" };
        page.Bands.Add(new() { Name = "ContextBand", Kind = kind, RepeatOnEveryPage = repeat, Height = 10, DataSourceName = "Rows", Components = [text] });
        state.ValidateReport(); return (state, text);
    }

    /// <summary>自然分页风险精确提示，仍是Warning且点击选择真实组件；编辑撤旧目标。</summary>
    [Theory]
    [InlineData(ReportBandKind.PageFooter, "不是本页最后一条记录")]
    [InlineData(ReportBandKind.PageHeader, "第一页可能没有当前行")]
    [InlineData(ReportBandKind.Overlay, "第一页可能没有当前行")]
    public void PageDecorationWarningExplainsVerifiedBoundary(ReportBandKind kind, string expected)
    {
        var (state, text) = Create(kind); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
        Assert.Equal(ReportValidationSeverity.Warning, issue.Severity); Assert.Contains(expected, issue.Message); Assert.Contains("参数", issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(text, state.SelectedComponent);
        state.MarkChanged(); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
    }

    /// <summary>只有启用重复的组头才提示换页触发记录；普通组头和组尾仍给首末计划行提示。</summary>
    [Theory]
    [InlineData(ReportBandKind.GroupHeader, true, true)]
    [InlineData(ReportBandKind.GroupHeader, false, false)]
    [InlineData(ReportBandKind.GroupFooter, true, false)]
    public void GroupWarningDependsOnActualRepeatPolicy(ReportBandKind kind, bool repeat, bool expected)
    {
        var (state, _) = Create(kind, repeat); var issue = Assert.Single(state.ValidationIssues, item => item.Code == "EXPRESSION_ROW_CONTEXT_UNVERIFIED");
        Assert.Equal(expected, issue.Message.Contains("触发新页", StringComparison.Ordinal)); Assert.Contains("首行/末行", issue.Message);
    }

    /// <summary>真实Razor问题列表显示页脚警告和可选择按钮，不仅在State中保留字符串；这不是桌面视觉验收。</summary>
    [Fact]
    public async Task ShellActuallyRendersFooterBoundaryWarning()
    {
        var (state, _) = Create(ReportBandKind.PageFooter);
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<DesignerShell>(ParameterView.Empty);
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        Assert.Contains("不是本页最后一条记录", html); Assert.Contains("页级汇总", html);
        Assert.Contains("validation-item warning", html); Assert.Contains("EXPRESSION_ROW_CONTEXT_UNVERIFIED", html);
    }

    private sealed class NoOpJavaScript : IJSRuntime
    {
        /// <summary>仅为后台Razor提供无副作用默认返回，不调用浏览器或设备。</summary>
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        /// <summary>取消作用域重载同样不执行任何脚本，仅满足渲染服务依赖。</summary>
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
